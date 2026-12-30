using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// Where a chunk is mostly solid: a bit for each of its 4x4x4 parts. Far chunks keep this when their blocks are gone, so
/// that <see cref="FarSkyLight"/> knows what stands between a place and the sky.
/// </summary>
/// <param name="Bits">Part (x, y, z) is bit x * 16 + y * 4 + z.</param>
public readonly record struct SolidParts(ulong Bits)
{
    /// <summary>Parts per axis.</summary>
    public const int Count = 4;
    private const int Cells = ChunkData.ChunkSize / Count, Half = Cells * Cells * Cells / 2;

    public bool this[int x, int y, int z] => (Bits >> (x * 16 + y * 4 + z) & 1) != 0;

    /// <param name="passes">By block ID: whether light gets through.</param>
    public static SolidParts Of(ReadOnlySpan<ushort> blocks, bool[] passes)
    {
        Span<byte> solid = stackalloc byte[64];
        solid.Clear();
        for (int i = 0; i < blocks.Length; i++)
            if (!passes[blocks[i]]) solid[(i >> 10) * 16 + (i >> 6 & 3) * 4 + (i >> 2 & 3)]++;
        return Of(solid);
    }

    /// <summary>From a density field (x fastest, then y) that starts one sample before the chunk.</summary>
    public static SolidParts OfDensity(ReadOnlySpan<float> field, int size)
    {
        Span<byte> solid = stackalloc byte[64];
        solid.Clear();
        for (int z = 0; z < 16; z++)
        for (int y = 0; y < 16; y++)
        {
            var row = field.Slice(1 + (y + 1) * size + (z + 1) * size * size, 16);
            for (int x = 0; x < 16; x++)
                if (Generation.TerrainGenerator.IsSolid(row[x])) solid[(x >> 2) * 16 + (y >> 2) * 4 + (z >> 2)]++;
        }
        return Of(solid);
    }

    private static SolidParts Of(ReadOnlySpan<byte> solid)
    {
        ulong bits = 0;
        for (int i = 0; i < solid.Length; i++) if (solid[i] >= Half) bits |= 1ul << i;
        return new(bits);
    }

    /// <summary>One of the chunk's octants, as the parts of the child that lies there.</summary>
    public SolidParts Octant(int x, int y, int z)
    {
        ulong bits = 0;
        for (int i = 0; i < 64; i++)
            if (this[x * 2 + (i >> 5), y * 2 + (i >> 3 & 1), z * 2 + (i >> 1 & 1)]) bits |= 1ul << i;
        return new(bits);
    }

    /// <summary>
    /// The parts of a chunk that need not be loaded itself: the nearest loaded far chunk around it tells, however coarse.
    /// Null where there is none.
    /// </summary>
    public static SolidParts? Find(ChunkCoord coord, Func<ChunkCoord, ChunkData?> chunk)
    {
        for (int level = Math.Max(1, (int)coord.LodLevel); level <= Settings.GameSettings.MaxLodLevels && Common.WorldWrap.HasLevel(level); level++)
        {
            if (chunk(LodTree.ParentOf(coord, level)) is not { } data) continue;
            var parts = data.SolidParts;
            for (int child = level - 1; child >= coord.LodLevel && parts.Bits is not (0 or ulong.MaxValue); child--)
            {
                var at = LodTree.ParentOf(coord, child);
                parts = parts.Octant(at.X & 1, at.Y & 1, at.Z & 1);
            }
            return parts;
        }
        return null;
    }
}
