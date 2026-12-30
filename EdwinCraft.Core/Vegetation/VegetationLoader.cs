using System.Collections.Concurrent;
using EdwinCraft.Core.Jobs;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// Works out vegetation tiles on the job scheduler. The owner asks with <see cref="Take"/> until the tile is there.
/// Calls come from one thread; only the jobs run elsewhere.
/// </summary>
public sealed class VegetationLoader<T>(JobScheduler scheduler, JobPriority priority, Func<VegetationTile, T> work) where T : class
{
    private readonly HashSet<VegetationTile> _pending = [];
    private ConcurrentQueue<(VegetationTile Tile, T? Result)> _done = new();
    private readonly Dictionary<VegetationTile, T> _results = [];
    // The owner asks for all it needs again and again, so results only pile up where it has long gone past.
    private const int MostResults = 128;

    /// <summary>Tiles that are waiting, being worked on, or done but not collected.</summary>
    public int Pending => _pending.Count;

    /// <summary>Starts a tile unless it is already on its way.</summary>
    public void Request(VegetationTile tile)
    {
        if (_results.ContainsKey(tile) || !_pending.Add(tile)) return;
        if (!scheduler.Enqueue(new Job(tile, work, _done), priority)) _pending.Remove(tile);
    }

    /// <summary>The next finished tile, or false. A tile whose work failed is dropped and may be requested again.</summary>
    public bool TryTake(out VegetationTile tile, out T result)
    {
        while (_done.TryDequeue(out var item))
        {
            _pending.Remove(item.Tile);
            if (item.Result is not { } r) continue;
            (tile, result) = (item.Tile, r);
            return true;
        }
        (tile, result) = (default, null!);
        return false;
    }

    /// <summary>The finished tile, handed out once, or null after making sure it is on its way.</summary>
    public T? Take(VegetationTile tile)
    {
        while (TryTake(out var finished, out var result)) _results[finished] = result;
        if (_results.Remove(tile, out var wanted)) return wanted;
        if (_results.Count > MostResults) _results.Clear();
        Request(tile);
        return null;
    }

    /// <summary>Drops everything, including what running jobs still deliver.</summary>
    public void Clear()
    {
        _done = new();
        _pending.Clear();
        _results.Clear();
    }

    private sealed class Job(VegetationTile tile, Func<VegetationTile, T> work, ConcurrentQueue<(VegetationTile, T?)> done) : IJob
    {
        public void Execute(JobContext context)
        {
            T? result = null;
            try { result = work(tile); }
            finally { done.Enqueue((tile, result)); }
        }

        public void Discard(JobContext? context) => done.Enqueue((tile, null));
    }
}
