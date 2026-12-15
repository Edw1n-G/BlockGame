using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Addresses the LOD octree as one flat array without pointers: every level owns a fixed range of it, a 3D grid that
/// repeats through the world (a chunk's cell is its coordinate modulo the grid size). Children and parents are found by
/// computing their coordinate and then its index, on the CPU here and by the same rule in <c>cull.comp</c>.
/// <para>
/// Two chunks share a cell only when they are a whole grid apart. The grid is at least as wide as the loaded area, so
/// that happens only while chunks from an old position still wait for their unload; the array's entries therefore carry
/// their coordinate, and <see cref="LodNodeSlots"/> decides which chunk keeps the cell.
/// </para>
/// </summary>
public sealed class LodGrid : IEquatable<LodGrid>
{
    /// <summary>One level's range of the array and its size in chunks of that level.</summary>
    public readonly record struct Level(int Base, int SizeX, int SizeY, int SizeZ)
    {
        public int Count => SizeX * SizeY * SizeZ;
    }

    /// <summary>
    /// Chunks added around the loaded radius on every side: the far rings are grown by one chunk for meshing, and the
    /// player moves a little before chunks behind them unload.
    /// </summary>
    public const int Margin = 4;

    private readonly Level[] _levels;
    public ReadOnlySpan<Level> Levels => _levels;
    /// <summary>Entries of the whole array.</summary>
    public int Count { get; }

    /// <param name="horizontal">Loaded horizontal radius per level, in chunks of that level.</param>
    /// <param name="vertical">Loaded vertical radius per level, in chunks of that level.</param>
    /// <param name="periodChunks">Wrap-around period in LOD0 chunks; 0 without wrapping.</param>
    public LodGrid(ReadOnlySpan<int> horizontal, ReadOnlySpan<int> vertical, int periodChunks = 0)
    {
        if (horizontal.IsEmpty || horizontal.Length != vertical.Length) throw new ArgumentException("Expected one radius pair per level.");
        _levels = new Level[horizontal.Length];
        int count = 0;
        for (int level = 0; level < _levels.Length; level++)
        {
            int width = Width(2 * (horizontal[level] + Margin) + 1, periodChunks >> level);
            int height = 2 * (vertical[level] + Margin) + 1;
            _levels[level] = new(count, width, height, width);
            count = checked(count + _levels[level].Count);
        }
        Count = count;
    }

    /// <summary>
    /// On a wrap-around world the grid must repeat a whole number of times per period, or cells would collide across the
    /// seam: the smallest divisor of the period that is wide enough, at most the period itself.
    /// </summary>
    internal static int Width(int needed, int period)
    {
        if (period <= 0) return needed;
        for (int width = needed; width < period; width++)
            if (period % width == 0) return width;
        return period;
    }

    /// <summary>Array index of a chunk, or -1 for a level the grid does not hold.</summary>
    public int IndexOf(ChunkCoord coord)
    {
        if (coord.LodLevel >= _levels.Length) return -1;
        var level = _levels[coord.LodLevel];
        return level.Base + (Mod(coord.X, level.SizeX) * level.SizeY + Mod(coord.Y, level.SizeY)) * level.SizeZ + Mod(coord.Z, level.SizeZ);
    }

    private static int Mod(int value, int size)
    {
        int r = value % size;
        return r < 0 ? r + size : r;
    }

    public bool Equals(LodGrid? other) => other is not null && _levels.AsSpan().SequenceEqual(other._levels);
    public override bool Equals(object? obj) => Equals(obj as LodGrid);
    public override int GetHashCode() => Count;
}
