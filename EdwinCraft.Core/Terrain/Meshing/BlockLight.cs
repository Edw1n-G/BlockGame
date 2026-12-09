using System.Buffers;
using System.Runtime.CompilerServices;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Block light (lanterns) for one chunk mesh: a breadth-first flood fill from every light-emitting block in the chunk's
/// 3×3×3 neighbourhood, losing one level per block and stopped by solid blocks. Only runs when that neighbourhood holds an
/// emitter, which ordinary terrain never does, so meshing generated terrain costs one cached scan per block array.
/// </summary>
public sealed class BlockLight : IDisposable
{
    private const int Size = 48; // 3 chunks per axis
    private const int Volume = Size * Size * Size;
    private const int BlockRegistryMaxLight = Blocks.BlockRegistry.MaxLight;
    private byte[] _levels;

    private BlockLight(byte[] levels) => _levels = levels;

    // Block arrays are never mutated after they are published (edits copy), so whether one holds an emitter is cached.
    private static readonly ConditionalWeakTable<ushort[], EmitterScan> Scans = new();
    private sealed record EmitterScan(ushort[] Emitters, bool Contains);

    /// <summary>Whether a chunk's blocks contain any of <paramref name="emitters"/> (cached per array).</summary>
    public static bool ContainsEmitter(ushort[]? blocks, ushort[] emitters)
    {
        if (blocks == null || emitters.Length == 0) return false;
        if (Scans.TryGetValue(blocks, out var scan) && ReferenceEquals(scan.Emitters, emitters)) return scan.Contains;
        bool contains = blocks.AsSpan().IndexOfAny(emitters) >= 0;
        Scans.AddOrUpdate(blocks, new EmitterScan(emitters, contains));
        return contains;
    }

    /// <summary>
    /// Floods light through the 27 block arrays (slot (dx+1)*9 + (dy+1)*3 + (dz+1), null = unloaded = dark and open).
    /// Returns null when none of them holds an emitter.
    /// </summary>
    /// <param name="emission">Light level of a block id, 0 for none.</param>
    /// <param name="passes">Whether light passes through a block id (air, water).</param>
    public static BlockLight? Compute(ushort[]?[] neighborhood, ushort[] emitters, Func<ushort, byte> emission, Func<ushort, bool> passes)
    {
        bool any = false;
        for (int i = 0; i < 27 && !any; i++) any = ContainsEmitter(neighborhood[i], emitters);
        if (!any) return null;

        var levels = ArrayPool<byte>.Shared.Rent(Volume);
        Array.Clear(levels, 0, Volume);
        // One bucket per level, processed from bright to dark: a cell gets its final level the first time it is
        // reached, so it is queued at most once.
        var buckets = new List<int>[BlockRegistryMaxLight + 1];
        for (int i = 0; i < buckets.Length; i++) buckets[i] = [];
        for (int slot = 0; slot < 27; slot++)
        {
            var blocks = neighborhood[slot];
            if (!ContainsEmitter(blocks, emitters)) continue;
            int ox = slot / 9 * 16, oy = slot / 3 % 3 * 16, oz = slot % 3 * 16;
            for (int i = 0; i < ChunkData.BlockCount; i++)
            {
                byte level = Math.Min(emission(blocks![i]), (byte)BlockRegistryMaxLight);
                if (level == 0) continue;
                buckets[level].Add(Index(ox + (i >> 8), oy + ((i >> 4) & 15), oz + (i & 15)));
            }
        }

        for (int level = BlockRegistryMaxLight; level >= 1; level--)
        {
            byte next = (byte)(level - 1);
            foreach (int cell in buckets[level])
            {
                if (levels[cell] >= level) continue;
                levels[cell] = (byte)level;
                if (next == 0) continue;
                int x = cell / (Size * Size), y = cell / Size % Size, z = cell % Size;
                Spread(x + 1, y, z); Spread(x - 1, y, z);
                Spread(x, y + 1, z); Spread(x, y - 1, z);
                Spread(x, y, z + 1); Spread(x, y, z - 1);

                void Spread(int nx, int ny, int nz)
                {
                    if ((uint)nx >= Size || (uint)ny >= Size || (uint)nz >= Size) return;
                    int n = Index(nx, ny, nz);
                    if (levels[n] >= next) return;
                    var blocks = neighborhood[nx / 16 * 9 + ny / 16 * 3 + nz / 16];
                    if (blocks != null && !passes(blocks[(nx & 15) * 256 + (ny & 15) * 16 + (nz & 15)])) return;
                    buckets[next].Add(n);
                }
            }
        }
        return new BlockLight(levels);
    }

    /// <summary>Light level at a position relative to the centre chunk (-16..31 per axis).</summary>
    public byte At(int x, int y, int z) => _levels[Index(x + 16, y + 16, z + 16)];

    private static int Index(int x, int y, int z) => (x * Size + y) * Size + z;

    public void Dispose()
    {
        if (_levels.Length == 0) return;
        ArrayPool<byte>.Shared.Return(_levels);
        _levels = [];
    }
}
