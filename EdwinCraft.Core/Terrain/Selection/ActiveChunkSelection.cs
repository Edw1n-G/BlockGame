using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>
/// The LOD0 chunks that are requested, and the region they were chosen for. Moves both together: a move either
/// completes or leaves the last region and its chunks as they were. Knows nothing of threads or the player;
/// <see cref="ChunkRequestor"/> decides when to move. One move at a time; the other members may run beside it.
/// </summary>
internal sealed class ActiveChunkSelection(IChunkLoader loader)
{
    private readonly object _gate = new();
    private readonly HashSet<ChunkCoord> _active = new();
    private readonly ChunkSelectionPlan _plan = new();
    private ChunkSelectionRegion? _region;

    public ChunkCoord[] Snapshot() { lock (_gate) return _active.ToArray(); }

    /// <summary>
    /// Requests the chunks that enter the selection and then unloads those that leave it. Returns false, with its own
    /// requests undone, once <paramref name="superseded"/> says so; an exception of the loader undoes them too.
    /// </summary>
    /// <param name="superseded">Asked often and also under this object's lock, so it must be cheap and take no lock.</param>
    public bool TryMove(ChunkCoord center, int horizontal, int vertical, Func<bool> superseded)
    {
        ChunkSelectionRegion? previous;
        lock (_gate) previous = _region;

        int applied = 0;
        bool completed = false;
        try
        {
            completed = _plan.TryBuild(previous, center, horizontal, vertical, superseded)
                && RequestAdded(superseded, ref applied) && TryCommit(superseded);
            return completed;
        }
        finally
        {
            if (!completed) RollBack(applied);
        }
    }

    /// <summary>
    /// Unloads everything and forgets the region. The caller first makes a running move superseded, so that it cannot
    /// commit its region over the empty selection.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _region = null;
            // Also cancels chunks that are still on their way and have no data yet.
            foreach (var coord in _active) loader.UnloadChunk(coord);
            loader.UnloadLoadedChunks();
            _active.Clear();
        }
    }

    private bool RequestAdded(Func<bool> superseded, ref int applied)
    {
        foreach (var coord in _plan.Added)
        {
            if (superseded()) return false;
            // Never hold the lock across a potentially blocking loader call.
            try { loader.RequestChunk(coord); }
            catch { loader.UnloadChunk(coord); throw; }
            lock (_gate)
            {
                if (superseded()) { loader.UnloadChunk(coord); return false; }
                _active.Add(coord);
                applied++;
            }
        }
        return true;
    }

    private bool TryCommit(Func<bool> superseded)
    {
        lock (_gate)
        {
            if (superseded()) return false;
            foreach (var coord in _plan.Removed)
            {
                loader.UnloadChunk(coord);
                _active.Remove(coord);
            }
            _region = _plan.Target;
            return true;
        }
    }

    // Keeps the last committed region valid: undoes only this move's additions.
    private void RollBack(int applied)
    {
        lock (_gate)
            for (int i = 0; i < applied; i++)
                if (_active.Remove(_plan.Added[i])) loader.UnloadChunk(_plan.Added[i]);
    }
}
