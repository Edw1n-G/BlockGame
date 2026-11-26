using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain.Meshing;
using System.Collections.Concurrent;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Tracks ownership of mesh requests and dispatches them under the upload limit.</summary>
internal sealed class MeshRequestCoordinator
{
    private long _generation;
    private readonly object _dispatchGate = new();
    private int _inFlight;
    internal int InFlight { get { lock (_dispatchGate) return _inFlight; } }
    public ConcurrentDictionary<ChunkCoord, long> Queued { get; } = new();
    public ConcurrentQueue<MeshRequest> Pending { get; } = new();

    public void Queue(ChunkCoord coord)
    {
        lock (_dispatchGate)
        {
            // Every edit supersedes in-flight work. Serialize publication so concurrent
            // callers cannot replace a newer generation with an older one.
            long generation = ++_generation;
            Queued[coord] = generation;
            Pending.Enqueue(new(coord, generation));
        }
    }

    public bool Complete(MeshRequest request) =>
        Queued.TryRemove(new KeyValuePair<ChunkCoord, long>(request.Coord, request.Generation));

    public void Dispatch(int limit, ConcurrentQueue<BaseMesher> uploads, JobScheduler? scheduler, ChunkProvider provider)
    {
        while (true)
        {
            MeshRequest request;
            lock (_dispatchGate)
            {
                // Reservations cover waiting/running jobs until their output is published.
                // Publishing precedes release, so this can over-count briefly but never under-count.
                if (_inFlight + uploads.Count >= limit || !Pending.TryDequeue(out request)) return;
                if (!Queued.TryGetValue(request.Coord, out long current) || current != request.Generation) continue;
                _inFlight++;
            }
            // Never acquire the scheduler lock while holding _dispatchGate: Stop calls Discard.
            var job = new MeshGenerateJob(request, provider, Release);
            // Bounded meshing takes priority over generation to get resident terrain on screen.
            if (scheduler is null || !scheduler.Enqueue(job, JobPriority.Interactive)) job.Discard(null);
        }
    }

    private void Release() { lock (_dispatchGate) _inFlight--; }
}
