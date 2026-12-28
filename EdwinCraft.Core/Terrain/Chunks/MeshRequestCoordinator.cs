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
    private int _inFlight, _farInFlight;
    /// <summary>
    /// Far meshes that may wait, run or await upload. Dispatch runs with every update and frame, so this also bounds how fast
    /// far terrain appears (at least 30,000 chunks per second). They are small (some 15 KB), so it is not part of the RAM setting.
    /// </summary>
    internal const int FarLimit = 512;
    internal int InFlight { get { lock (_dispatchGate) return _inFlight; } }
    public ConcurrentDictionary<ChunkCoord, long> Queued { get; } = new();
    public ConcurrentQueue<MeshRequest> Pending { get; } = new();
    /// <summary>
    /// Far-terrain (LOD 1 and up) requests: under their own limit and behind LOD0 meshes, but they do not wait for all of
    /// those. A world that loads shows its coarse levels early, and the finer ones need them.
    /// </summary>
    public ConcurrentQueue<MeshRequest> FarPending { get; } = new();
    /// <summary>Remeshes caused by block edits; dispatched ahead of streaming work and outside the RAM limit.</summary>
    public ConcurrentQueue<MeshRequest> Urgent { get; } = new();
    // Coordinates whose newest request is urgent, so a later streaming remesh cannot demote an edit.
    private readonly HashSet<ChunkCoord> _urgentCoords = new();

    public void Queue(ChunkCoord coord, bool urgent = false)
    {
        lock (_dispatchGate)
        {
            // Every edit supersedes in-flight work. Serialize publication so concurrent
            // callers cannot replace a newer generation with an older one.
            urgent |= _urgentCoords.Contains(coord);
            long generation = ++_generation;
            Queued[coord] = generation;
            if (urgent)
            {
                _urgentCoords.Add(coord);
                Urgent.Enqueue(new(coord, generation, true));
            }
            else (coord.LodLevel > 0 ? FarPending : Pending).Enqueue(new(coord, generation));
        }
    }

    /// <summary>A request the caller builds at once instead of waiting for <see cref="Dispatch"/>.</summary>
    public MeshRequest Reserve(ChunkCoord coord)
    {
        lock (_dispatchGate) return new(coord, Queued[coord] = ++_generation);
    }

    public bool Complete(MeshRequest request)
    {
        if (!Queued.TryRemove(new KeyValuePair<ChunkCoord, long>(request.Coord, request.Generation))) return false;
        if (request.Urgent) lock (_dispatchGate) _urgentCoords.Remove(request.Coord);
        return true;
    }

    /// <summary>Drops a coordinate's request on unload.</summary>
    public void Forget(ChunkCoord coord)
    {
        lock (_dispatchGate)
        {
            Queued.TryRemove(coord, out _);
            _urgentCoords.Remove(coord);
        }
    }

    /// <summary>
    /// Starts every edit remesh at once on the NextFrame queue. Edits are few and the player waits for
    /// them, so they skip the streaming backlog and the RAM limit (they still count toward it).
    /// </summary>
    public void DispatchUrgent(JobScheduler? scheduler, ChunkProvider provider)
    {
        while (true)
        {
            MeshRequest request;
            lock (_dispatchGate)
            {
                if (!Urgent.TryDequeue(out request)) return;
                if (!Queued.TryGetValue(request.Coord, out long current) || current != request.Generation) continue;
                _inFlight++;
            }
            var job = new MeshGenerateJob(request, provider, Release);
            if (scheduler is null || !scheduler.Enqueue(job, JobPriority.NextFrame)) job.Discard(null);
        }
    }

    public void Dispatch(int limit, ConcurrentQueue<BaseMesher> uploads, JobScheduler? scheduler, ChunkProvider provider,
        ConcurrentQueue<BaseMesher>? farUploads = null)
    {
        DispatchUrgent(scheduler, provider);
        while (true)
        {
            MeshRequest request;
            lock (_dispatchGate)
            {
                // Reservations cover waiting/running jobs until their output is published.
                // Publishing precedes release, so this can over-count briefly but never under-count.
                if (_inFlight - _farInFlight + uploads.Count >= limit || !Pending.TryDequeue(out request)) break;
                if (!Queued.TryGetValue(request.Coord, out long current) || current != request.Generation) continue;
                _inFlight++;
            }
            // Never acquire the scheduler lock while holding _dispatchGate: Stop calls Discard.
            var job = new MeshGenerateJob(request, provider, Release);
            // Bounded meshing takes priority over generation to get resident terrain on screen.
            if (scheduler is null || !scheduler.Enqueue(job, JobPriority.Interactive)) job.Discard(null);
        }
        while (true)
        {
            MeshRequest request;
            lock (_dispatchGate)
            {
                int far = farUploads?.Count ?? 0;
                if (_farInFlight + far >= FarLimit ||
                    !FarPending.TryDequeue(out request)) return;
                if (!Queued.TryGetValue(request.Coord, out long current) || current != request.Generation) continue;
                _inFlight++;
                _farInFlight++;
            }
            var job = new MeshGenerateJob(request, provider, ReleaseFar);
            // Shares the workers with nearby generation; nearby meshes come first.
            if (scheduler is null || !scheduler.Enqueue(job, JobPriority.Streaming)) job.Discard(null);
        }
    }

    private void ReleaseFar() { lock (_dispatchGate) { _inFlight--; _farInFlight--; } }
    private void Release() { lock (_dispatchGate) _inFlight--; }
}
