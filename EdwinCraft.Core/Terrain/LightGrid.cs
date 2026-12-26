using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// How much light gets to each cell of a cube of chunks around the player: from the sky, which makes caves dark, and from
/// placed lanterns. Both spread through open cells and lose one level per block, but the light of the sky falls straight
/// down without loss. One computation takes some ten milliseconds, so it belongs on a worker; one thread at a time.
/// </summary>
public sealed class LightGrid
{
    /// <summary>Chunks per axis.</summary>
    public const int Chunks = 8;
    /// <summary>Cells per axis.</summary>
    public const int Size = Chunks * ChunkData.ChunkSize;
    private const int MaxLevel = BlockRegistry.MaxLight;
    // Positions of the four-bit values in a cell, as the texture format B4G4R4A4 has them.
    private const int Open = 0, Sky = 4, Lamp = 8;
    private const ushort IsOpen = MaxLevel << Open;

    /// <summary>
    /// A cell per block, x first, then y, then z: 15 for an open cell, light of the sky and light of lanterns, each four
    /// bits. Cells light does not pass are 0, so that a blend of neighbouring cells divided by the first value leaves
    /// walls out. So is the outermost layer, which saves asking whether a neighbour is still inside.
    /// </summary>
    public ushort[] Cells { get; } = new ushort[Size * Size * Size];

    /// <summary>The chunk with the lowest coordinates.</summary>
    public ChunkCoord Corner { get; private set; }

    // Cells to spread from, by level.
    private readonly List<int>[] _waiting = [.. Enumerable.Range(0, MaxLevel + 1).Select(_ => new List<int>())];

    // For the blocks of chunks that keep them packed.
    private readonly ushort[] _blocks = new ushort[ChunkData.BlockCount];

    /// <summary>The corner of the cube whose middle is nearest to a place: at most half a chunk away on each axis.</summary>
    public static ChunkCoord CornerAround(Vector3 place)
    {
        return new(Along(place.X), Along(place.Y), Along(place.Z), 0);
        static int Along(float at) => (int)MathF.Floor(at / ChunkData.ChunkSize + 0.5f) - Chunks / 2;
    }

    /// <param name="above">Chunks above the cube that can still shade it.</param>
    /// <param name="chunk">The loaded chunks; what is not loaded counts as open.</param>
    public void Compute(ChunkCoord corner, int above, Func<ChunkCoord, ChunkData?> chunk, BlockRegistry blocks)
    {
        Corner = corner;
        Array.Clear(Cells);
        bool[] passes = [.. Enumerable.Range(0, blocks.BlockCount).Select(id => id == 0 || blocks.IsSeeThrough((ushort)id))];
        byte[] emission = [.. Enumerable.Range(0, blocks.BlockCount).Select(id => Math.Min(blocks.GetLightEmission((ushort)id), (byte)MaxLevel))];

        // Per column of a chunk whether the sky is still seen from here.
        var seesSky = new bool[ChunkData.ChunkArea];
        for (int cx = 0; cx < Chunks; cx++)
        for (int cz = 0; cz < Chunks; cz++)
        {
            Array.Fill(seesSky, true);
            for (int cy = Chunks - 1 + above; cy >= 0; cy--)
            {
                var data = chunk(new ChunkCoord(WorldWrap.Chunk(corner.X + cx, 0), corner.Y + cy, WorldWrap.Chunk(corner.Z + cz, 0), 0))?.ReadBlocks(_blocks);
                if (cy >= Chunks) Shade(data, seesSky, passes);
                else Fill(data, cx, cy, cz, seesSky, passes, emission);
            }
        }
        Spread(Lamp);
        // Most cells under the sky are surrounded by others; only the rest has something to spread.
        for (int i = Size * Size; i < Cells.Length - Size * Size; i++)
            if (Level(i, Sky) == MaxLevel && (CanTake(i - 1) || CanTake(i + 1) || CanTake(i - Size * Size) || CanTake(i + Size * Size)))
                _waiting[MaxLevel].Add(i);
        Spread(Sky);

        bool CanTake(int cell) => Cells[cell] != 0 && Level(cell, Sky) < MaxLevel;
    }

    private static void Shade(ushort[]? blocks, bool[] seesSky, bool[] passes)
    {
        if (blocks == null) return;
        for (int i = 0; i < blocks.Length; i++)
            if (!passes[blocks[i]]) seesSky[(i >> 8) * ChunkData.ChunkSize + (i & 15)] = false;
    }

    private void Fill(ushort[]? blocks, int cx, int cy, int cz, bool[] seesSky, bool[] passes, byte[] emission)
    {
        const int size = ChunkData.ChunkSize;
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            ref bool sky = ref seesSky[x * size + z];
            int wx = cx * size + x, wz = cz * size + z;
            bool edge = wx is 0 or Size - 1 || wz is 0 or Size - 1;
            for (int y = size - 1; y >= 0; y--)
            {
                int wy = cy * size + y;
                ushort block = blocks?[ChunkData.ToIndex(x, y, z)] ?? 0;
                bool open = passes[block];
                sky &= open;
                if (edge || wy is 0 or Size - 1) continue;
                int cell = (wz * Size + wy) * Size + wx;
                if (open) Cells[cell] = (ushort)(IsOpen | (sky ? MaxLevel << Sky : 0));
                if (emission[block] > 0) _waiting[emission[block]].Add(cell);
            }
        }
    }

    private int Level(int cell, int light) => Cells[cell] >> light & MaxLevel;

    // From bright to dark, so nearly every cell gets its final level the first time it is reached.
    private void Spread(int light)
    {
        for (int level = MaxLevel; level > 1; level--)
        {
            foreach (int cell in _waiting[level])
            {
                if (Level(cell, light) > level) continue; // Reached again by something brighter.
                Visit(cell - 1); Visit(cell + 1);
                Visit(cell - Size); Visit(cell + Size);
                Visit(cell - Size * Size); Visit(cell + Size * Size);
            }

            void Visit(int cell)
            {
                if (Cells[cell] == 0 || Level(cell, light) >= level - 1) return;
                Cells[cell] = (ushort)(Cells[cell] & ~(MaxLevel << light) | (level - 1) << light);
                _waiting[level - 1].Add(cell);
            }
        }
        foreach (var cells in _waiting) cells.Clear();
    }

    /// <summary>Light of the sky and of lanterns at a cell of the cube, counted from its corner; both 0 where light does not pass.</summary>
    public (int Sky, int Lamp) At(int x, int y, int z)
    {
        int cell = (z * Size + y) * Size + x;
        return (Level(cell, Sky), Level(cell, Lamp));
    }
}
