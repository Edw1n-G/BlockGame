using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Gives every resident chunk an entry in a list without gaps to speak of, and says which entry holds each cell of a
/// <see cref="LodGrid"/>: most cells are empty, so only the cells, a number each, need room for all of them. When two resident chunks want the same cell, the one nearer
/// the player holds it: the other lies outside the loaded area and is about to unload. It waits in case the holder
/// leaves first. Main thread only.
/// </summary>
public sealed class LodNodeSlots(LodGrid grid)
{
    // Entry + 1; 0 is an empty cell.
    private readonly uint[] _cells = new uint[grid.Count];
    private readonly List<ChunkCoord?> _entries = [];
    private readonly Stack<int> _free = [];
    private readonly HashSet<ChunkCoord> _waiting = [];

    public LodGrid Grid => grid;
    public int Waiting => _waiting.Count;
    /// <summary>The entry + 1 that holds each cell; 0 for an empty one.</summary>
    public ReadOnlySpan<uint> Cells => _cells;
    /// <summary>End of the used part of the list of entries.</summary>
    public int End => _entries.Count;
    public ChunkCoord? Holder(int index) => _entries[index];

    /// <summary>
    /// Adds or updates a resident chunk. True when it holds its cell, so its entry at <paramref name="index"/> must be
    /// written; false when a nearer chunk does.
    /// </summary>
    public bool Publish(ChunkCoord coord, ChunkCoord player, out int index)
    {
        index = -1;
        int cell = grid.IndexOf(coord);
        if (cell < 0) return false;
        index = (int)_cells[cell] - 1;
        if (index >= 0 && _entries[index] is { } holder && holder != coord)
        {
            if (DistanceSquared(coord, player) >= DistanceSquared(holder, player)) { _waiting.Add(coord); return false; }
            _waiting.Add(holder);
        }
        _waiting.Remove(coord);
        if (index < 0)
        {
            if (!_free.TryPop(out index)) { index = _entries.Count; _entries.Add(null); }
            _cells[cell] = (uint)index + 1;
        }
        _entries[index] = coord;
        return true;
    }

    /// <summary>Removes a chunk that is no longer resident. True when its cell became free. Its entry at
    /// <paramref name="index"/> is only given to another chunk after <see cref="Free"/>.</summary>
    public bool Remove(ChunkCoord coord, out int index)
    {
        index = -1;
        int cell = grid.IndexOf(coord);
        if (cell < 0) return false;
        _waiting.Remove(coord);
        index = (int)_cells[cell] - 1;
        if (index < 0 || _entries[index] != coord) return false;
        _entries[index] = null;
        _cells[cell] = 0;
        return true;
    }

    /// <summary>Lets the entry of a removed chunk be used again.</summary>
    public void Free(int index) => _free.Push(index);

    /// <summary>
    /// Takes the waiting chunks, to publish them again: a holder may have left, or the player may have come nearer to a
    /// waiting chunk. Nothing waits in ordinary movement.
    /// </summary>
    public void TakeWaiting(List<ChunkCoord> destination)
    {
        destination.AddRange(_waiting);
        _waiting.Clear();
    }

    private static long DistanceSquared(ChunkCoord coord, ChunkCoord player)
    {
        var center = LodTree.ParentOf(player, coord.LodLevel);
        long x = WorldWrap.ChunkDelta(coord.X - center.X, coord.LodLevel), y = coord.Y - center.Y, z = WorldWrap.ChunkDelta(coord.Z - center.Z, coord.LodLevel);
        return x * x + y * y + z * z;
    }
}
