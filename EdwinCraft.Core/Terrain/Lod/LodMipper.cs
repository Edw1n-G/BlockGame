using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Builds LOD1 cells (2³ blocks each) from real LOD0 blocks, so edited chunks show their edits, buildings and trees in
/// the distance instead of the generator's terrain (plan phase 2, first step).
/// </summary>
public static class LodMipper
{
    /// <summary>
    /// The cell for the 2³ blocks at local (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>) (even)
    /// of a chunk; null blocks are all air. Solid when at least half of the blocks are, which matches the generator's
    /// sample at the cell's lowest block on a flat surface. The block is the most common one, and on a tie the one
    /// from the upper layer, since that is the one seen from above (grass over dirt).
    /// </summary>
    public static ushort Mip(ushort[]? blocks, int x, int y, int z)
    {
        if (blocks is null) return 0;
        Span<ushort> ids = stackalloc ushort[8];
        Span<int> counts = stackalloc int[8];
        int kinds = 0, solid = 0;
        // Upper layer first, so a tie keeps the first (upper) block.
        for (int dy = 1; dy >= 0; dy--)
        for (int dx = 0; dx < 2; dx++)
        for (int dz = 0; dz < 2; dz++)
        {
            ushort id = blocks[ChunkData.ToIndex(x + dx, y + dy, z + dz)];
            if (id == 0) continue;
            solid++;
            int k = ids[..kinds].IndexOf(id);
            if (k < 0) { k = kinds++; ids[k] = id; counts[k] = 0; }
            counts[k]++;
        }
        if (solid < 4) return 0;
        int best = 0;
        for (int k = 1; k < kinds; k++)
            if (counts[k] > counts[best]) best = k;
        return ids[best];
    }

    /// <summary>
    /// Writes mipped cells over <paramref name="cells"/> (<paramref name="size"/>³, x * size² + y * size + z, cell 0 at
    /// block <paramref name="originX"/>, <paramref name="originY"/>, <paramref name="originZ"/>, all even) wherever
    /// <paramref name="edited"/> has real blocks for the LOD0 chunk below. Allocates the cells when they were all air
    /// (null). Returns whether any chunk was mipped in.
    /// </summary>
    public static bool Overlay(ref ushort[]? cells, int size, int originX, int originY, int originZ,
        Func<ChunkCoord, ChunkData?> edited)
    {
        bool any = false;
        int last = 2 * size - 1;
        int firstX = originX >> 4, lastX = (originX + last) >> 4;
        int firstY = originY >> 4, lastY = (originY + last) >> 4;
        int firstZ = originZ >> 4, lastZ = (originZ + last) >> 4;
        for (int cx = firstX; cx <= lastX; cx++)
        for (int cy = firstY; cy <= lastY; cy++)
        for (int cz = firstZ; cz <= lastZ; cz++)
        {
            if (cy < short.MinValue || cy > short.MaxValue) continue;
            var coord = new ChunkCoord(WorldWrap.Chunk(cx, 0), cy, WorldWrap.Chunk(cz, 0), 0);
            if (edited(coord) is not { } chunk) continue;
            ushort[]? blocks = chunk.Blocks;
            cells ??= new ushort[size * size * size];
            any = true;
            // The cells inside this chunk: a cell never straddles two chunks, since both start at even blocks.
            int x0 = Math.Max(0, (cx * 16 - originX) / 2), x1 = Math.Min(size, (cx * 16 + 16 - originX) / 2);
            int y0 = Math.Max(0, (cy * 16 - originY) / 2), y1 = Math.Min(size, (cy * 16 + 16 - originY) / 2);
            int z0 = Math.Max(0, (cz * 16 - originZ) / 2), z1 = Math.Min(size, (cz * 16 + 16 - originZ) / 2);
            for (int x = x0; x < x1; x++)
            for (int y = y0; y < y1; y++)
            for (int z = z0; z < z1; z++)
                cells[(x * size + y) * size + z] = Mip(blocks, originX + 2 * x - cx * 16, originY + 2 * y - cy * 16, originZ + 2 * z - cz * 16);
        }
        return any;
    }

    /// <summary>Smooth levels mip edits in up to this level; above it a sample spans several LOD0 chunks.</summary>
    public const int MaxSmoothLevel = 4;

    /// <summary>
    /// Replaces density samples (<paramref name="points"/>³, x fastest, negative = solid, sample 0 at block
    /// <paramref name="originX"/>, <paramref name="originY"/>, <paramref name="originZ"/>, spaced
    /// <paramref name="step"/>) inside edited LOD0 chunks by the share of solid blocks in the step³ box from the sample
    /// on: solid when at least half are, like <see cref="Mip"/>. Returns whether any sample changed.
    /// </summary>
    public static bool OverlayDensity(Span<float> density, int points, int originX, int originY, int originZ, int step,
        Func<ChunkCoord, ChunkData?> edited)
    {
        if (step > 16) return false;
        bool any = false;
        ChunkCoord cached = default;
        ChunkData? chunk = null;
        bool haveCached = false;
        for (int k = 0; k < points; k++)
        for (int j = 0; j < points; j++)
        for (int i = 0; i < points; i++)
        {
            int bx = originX + i * step, by = originY + j * step, bz = originZ + k * step;
            int cy = by >> 4;
            if (cy < short.MinValue || cy > short.MaxValue) continue;
            var coord = new ChunkCoord(WorldWrap.Chunk(bx >> 4, 0), cy, WorldWrap.Chunk(bz >> 4, 0), 0);
            if (!haveCached || !coord.Equals(cached))
            {
                cached = coord;
                haveCached = true;
                chunk = edited(coord);
            }
            if (chunk is null) continue;
            density[i + (j + k * points) * points] = 0.4999f - SolidShare(chunk.Blocks, bx & 15, by & 15, bz & 15, step);
            any = true;
        }
        return any;
    }

    private static float SolidShare(ushort[]? blocks, int x0, int y0, int z0, int step)
    {
        if (blocks is null) return 0;
        int solid = 0;
        for (int x = x0; x < x0 + step; x++)
        for (int y = y0; y < y0 + step; y++)
        for (int z = z0; z < z0 + step; z++)
            if (blocks[ChunkData.ToIndex(x, y, z)] != 0) solid++;
        return solid / (float)(step * step * step);
    }
}
