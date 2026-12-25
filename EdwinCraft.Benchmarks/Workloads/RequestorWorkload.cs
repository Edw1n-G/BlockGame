using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Benchmarks.Workloads;

public sealed class RequestorWorkload : IDisposable
{
    public const int BurstLength = 32;
    public const int Horizontal = 8;
    public const int Vertical = 5;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly JobScheduler _scheduler = new();
    private readonly ChunkProvider _provider;
    private readonly Focus _focus = new();
    private readonly ChunkRequestor _requestor;
    private readonly GatedLoader? _gated;

    /// <summary>Holds the first request until the burst of movements is over.</summary>
    private sealed class GatedLoader(ChunkProvider provider) : IChunkLoader
    {
        public readonly ManualResetEventSlim Entered = new();
        public readonly ManualResetEventSlim Release = new();
        public ChunkPipelineMetrics Metrics => provider.Metrics;

        public void RequestChunk(ChunkCoord coord)
        {
            if (!Entered.IsSet)
            {
                Entered.Set();
                if (!Release.Wait(Timeout)) throw new TimeoutException("Notification burst did not finish");
            }
            provider.RequestChunk(coord);
        }

        public void UnloadChunk(ChunkCoord coord) => provider.UnloadChunk(coord);
        public void UnloadLoadedChunks() => provider.UnloadLoadedChunks();
    }

    private sealed class Focus : IChunkFocus
    {
        public event Action<ChunkCoord>? OnChunkChanged;
        public void MoveTo(ChunkCoord coord) => OnChunkChanged?.Invoke(coord);
    }

    public RequestorWorkload(bool burst)
    {
        var settings = new GameSettings { RenderDistance = Horizontal, VerticalRenderDistance = Vertical };
        _provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance, _scheduler, settings);
        if (burst) _gated = new GatedLoader(_provider);
        _requestor = new ChunkRequestor(_focus, (IChunkLoader?)_gated ?? _provider, settings);
    }

    public void Run()
    {
        _focus.MoveTo(new(0, 0, 0, 0));
        if (_gated is not null)
        {
            try
            {
                if (!_gated.Entered.Wait(Timeout)) throw new TimeoutException("First request did not arrive");
                for (int i = 1; i <= BurstLength; i++)
                {
                    _focus.MoveTo(new(i, 0, i, 0));
                }
            }
            finally { _gated.Release.Set(); }
        }
        if (!_requestor.CurrentUpdate.Wait(Timeout)) throw new TimeoutException("Selection did not finish");
    }

    public string Validate()
    {
        int end = _gated is null ? 0 : BurstLength;
        var expected = WorkloadCatalog.Select(new ChunkCoord(end, 0, end, 0), Horizontal, Vertical);
        var actual = _requestor.SnapshotActiveChunks();
        int obsolete = _gated is null ? 0 : 1;
        var counts = _provider.Metrics.Snapshot();
        if (!expected.SetEquals(actual) || counts.SelectionCommits != 1 || counts.SelectionRollbacks != obsolete ||
            counts.Requested != expected.Count + obsolete || _scheduler.QueueDepths.Generation != counts.Requested)
            throw new InvalidOperationException("Unexpected committed selection, rollback count or enqueued work");
        return OutputChecks.Selection(actual);
    }

    public void Dispose()
    {
        _gated?.Release.Set();
        if (!_requestor.Stop(Timeout)) throw new TimeoutException("Requestor did not stop");
        _scheduler.Stop();
        _provider.Dispose();
        _gated?.Entered.Dispose();
        _gated?.Release.Dispose();
    }
}
