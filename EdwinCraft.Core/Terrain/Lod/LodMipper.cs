using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Builds far cells from real LOD0 blocks, so edited chunks show their edits, buildings and trees in the distance
/// instead of the generator's terrain (plan phase 2, first step).
/// </summary>
public static class LodMipper
{
    /// <summary>Far levels show edits up to this one, whose cells are as large as a LOD0 chunk.</summary>
    public const int MaxEditLevel = 4;

    /// <summary>
    /// The cell for the 2³ cells at (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>) (even) of a cube
    /// with <paramref name="side"/> cells per axis (x * side² + y * side + z). Solid when at least half of them are,
    /// which matches the generator's sample at the cell's lowest block on a flat surface. The block is the most common
    /// one, and on a tie the one from the upper layer, since that is the one seen from above (grass over dirt).
    /// </summary>
    public static ushort Mip(ReadOnlySpan<ushort> cells, int side, int x, int y, int z)
    {
        Span<ushort> ids = stackalloc ushort[8];
        Span<int> counts = stackalloc int[8];
        int kinds = 0, solid = 0;
        // Upper layer first, so a tie keeps the first (upper) block.
        for (int dy = 1; dy >= 0; dy--)
        for (int dx = 0; dx < 2; dx++)
        for (int dz = 0; dz < 2; dz++)
        {
            ushort id = cells[((x + dx) * side + y + dy) * side + z + dz];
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

    private const int HalvedCells = 8 * 8 * 8;

    /// <summary>The first step of <see cref="Shrink"/>, which can go on from its result.</summary>
    internal static void Halve(ReadOnlySpan<ushort> blocks, Span<ushort> target) => Shrink(blocks, 2, target);

    /// <summary>
    /// Shrinks a chunk's blocks to cells of <paramref name="step"/> blocks (2, 4, 8 or 16) into
    /// <paramref name="target"/>, one halving at a time: a single count over a large cell would turn a meadow into
    /// dirt, while halving keeps the upper block at every step. <paramref name="target"/> needs room for the first
    /// halving (8³ cells); the result fills its first (16 / step)³ cells.
    /// </summary>
    internal static void Shrink(ReadOnlySpan<ushort> blocks, int step, Span<ushort> target)
    {
        ReadOnlySpan<ushort> source = blocks;
        // It may have been halved already.
        int full = blocks.Length == HalvedCells ? ChunkData.ChunkSize / 2 : ChunkData.ChunkSize;
        if (full == ChunkData.ChunkSize / step) blocks.CopyTo(target);
        for (int side = full; side > ChunkData.ChunkSize / step; side /= 2)
        {
            int half = side / 2;
            // In place after the first pass: a cell is written at or before the first cell it is read from, and every
            // later cell reads only from further on.
            for (int x = 0, i = 0; x < half; x++)
            for (int y = 0; y < half; y++)
            for (int z = 0; z < half; z++, i++)
                target[i] = Mip(source, side, 2 * x, 2 * y, 2 * z);
            source = target;
        }
    }

    /// <summary>
    /// Writes shrunk blocks over <paramref name="cells"/> (<paramref name="size"/>³, x * size² + y * size + z, cell 0 at
    /// block <paramref name="originX"/>, <paramref name="originY"/>, <paramref name="originZ"/>, all multiples of
    /// <paramref name="step"/>, the cell size in blocks) wherever <paramref name="edited"/> has real blocks for the LOD0
    /// chunk below, or <paramref name="halved"/> has them at half their size. Allocates the cells when they were all air
    /// (null). Returns whether any chunk was written.
    /// </summary>
    public static bool Overlay(ref ushort[]? cells, int size, int originX, int originY, int originZ, int step,
        Func<ChunkCoord, ChunkData?> edited, Func<ChunkCoord, ushort[]?>? halved = null)
    {
        if (step > ChunkData.ChunkSize) return false;
        bool any = false;
        int last = step * size - 1, side = ChunkData.ChunkSize / step;
        Span<ushort> shrunk = stackalloc ushort[8 * 8 * 8];
        int firstX = originX >> 4, lastX = (originX + last) >> 4;
        int firstY = originY >> 4, lastY = (originY + last) >> 4;
        int firstZ = originZ >> 4, lastZ = (originZ + last) >> 4;
        for (int cx = firstX; cx <= lastX; cx++)
        for (int cy = firstY; cy <= lastY; cy++)
        for (int cz = firstZ; cz <= lastZ; cz++)
        {
            if (cy < short.MinValue || cy > short.MaxValue) continue;
            var coord = new ChunkCoord(WorldWrap.Chunk(cx, 0), cy, WorldWrap.Chunk(cz, 0), 0);
            var real = edited(coord);
            var half = real is null ? halved?.Invoke(coord) : null;
            if (real is null && half is null) continue;
            cells ??= new ushort[size * size * size];
            any = true;
            if ((half ?? real!.Blocks) is { } blocks) Shrink(blocks, step, shrunk);
            else shrunk.Clear();
            // Cell coordinates of the chunk's corner; a cell never straddles two chunks, since its size divides theirs.
            int x0 = (cx * 16 - originX) / step, y0 = (cy * 16 - originY) / step, z0 = (cz * 16 - originZ) / step;
            for (int x = Math.Max(0, x0); x < Math.Min(size, x0 + side); x++)
            for (int y = Math.Max(0, y0); y < Math.Min(size, y0 + side); y++)
            for (int z = Math.Max(0, z0); z < Math.Min(size, z0 + side); z++)
                cells[(x * size + y) * size + z] = shrunk[((x - x0) * side + y - y0) * side + z - z0];
        }
        return any;
    }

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
