using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Which chunk holds each cell of a <see cref="LodGrid"/>. When two resident chunks want the same cell, the one nearer
/// the player holds it: the other lies outside the loaded area and is about to unload. It waits in case the holder
/// leaves first. Main thread only.
/// </summary>
public sealed class LodNodeSlots(LodGrid grid)
{
    private readonly ChunkCoord?[] _holders = new ChunkCoord?[grid.Count];
    private readonly HashSet<ChunkCoord> _waiting = [];

    public LodGrid Grid => grid;
    public int Waiting => _waiting.Count;
    public ChunkCoord? Holder(int index) => _holders[index];

    /// <summary>
    /// Adds or updates a resident chunk. True when it holds its cell at <paramref name="index"/>, so the entry must be
    /// written; false when a nearer chunk does.
    /// </summary>
    public bool Publish(ChunkCoord coord, ChunkCoord player, out int index)
    {
        index = grid.IndexOf(coord);
        if (index < 0) return false;
        if (_holders[index] is { } holder && holder != coord)
        {
            if (DistanceSquared(coord, player) >= DistanceSquared(holder, player)) { _waiting.Add(coord); return false; }
            _waiting.Add(holder);
        }
        _waiting.Remove(coord);
        _holders[index] = coord;
        return true;
    }

    /// <summary>Removes a chunk that is no longer resident. True when its cell at <paramref name="index"/> became free.</summary>
    public bool Remove(ChunkCoord coord, out int index)
    {
        index = grid.IndexOf(coord);
        if (index < 0) return false;
        _waiting.Remove(coord);
        if (_holders[index] != coord) return false;
        _holders[index] = null;
        return true;
    }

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
        var center = Selection.LodRing.ParentOf(player, coord.LodLevel);
        long x = WorldWrap.ChunkDelta(coord.X - center.X, coord.LodLevel), y = coord.Y - center.Y, z = WorldWrap.ChunkDelta(coord.Z - center.Z, coord.LodLevel);
        return x * x + y * y + z * z;
    }
}
