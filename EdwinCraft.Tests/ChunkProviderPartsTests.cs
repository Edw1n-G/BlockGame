using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

/// <summary>The parts of <see cref="ChunkProvider"/>, each on its own without an engine.</summary>
public class ChunkProviderPartsTests
{
    private static readonly ChunkCoord Origin = new(0, 0, 0, 0);
    private readonly ChunkLifetimeStore _lifetime = new();
    private readonly MeshRequestCoordinator _meshRequests = new();
    private readonly ChunkPipelineMetrics _metrics = new();
    // Never started, so jobs stay in its queues.
    private readonly JobScheduler _scheduler = new();
    private readonly ChunkMeshResources _resources;
    private readonly ChunkMeshPublisher _meshes;

    public ChunkProviderPartsTests()
    {
        _resources = new(_lifetime.Gate);
        _meshes = new(_lifetime, _meshRequests, _resources, _metrics);
    }

    private ChunkData Load(ChunkCoord coord) => _lifetime.Data[coord] = new ChunkData(coord);

    private ChunkRequests Requests() => new(_lifetime, _resources.Resident, _scheduler, _metrics);

    [Fact]
    public void AChunkIsRequestedOnceUntilItsRequestEnds()
    {
        var requests = Requests();
        requests.Request(Origin, JobPriority.Streaming);
        requests.Request(Origin, JobPriority.Background);
        Assert.Equal(1, _scheduler.QueueDepths.Generation);
        Assert.Equal(1, _metrics.Snapshot().Requested);

        lock (_lifetime.Gate) _lifetime.Cancel(Origin);
        requests.Request(Origin, JobPriority.Streaming);
        Assert.Equal(2, _metrics.Snapshot().Requested);
    }

    [Fact]
    public void ALoadedChunkIsNotRequested()
    {
        Load(Origin);
        Requests().Request(Origin, JobPriority.Streaming);
        Assert.Equal(0, _metrics.Snapshot().Requested);
    }

    [Fact]
    public void ARequestAStoppedSchedulerRefusesIsNotLeftPending()
    {
        _scheduler.Stop();
        var requests = Requests();
        requests.Request(Origin, JobPriority.Streaming);
        Assert.NotNull(requests.Begin(Origin));
    }

    [Fact]
    public void AChunkIsMeshedOnlyOnceAllNeighborsAreLoaded()
    {
        var neighbors = new List<ChunkCoord>();
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
            if (x != 0 || y != 0 || z != 0) neighbors.Add(new(x, y, z, 0));
        Load(Origin);
        foreach (var neighbor in neighbors)
        {
            _meshes.Remesh(Origin);
            Assert.Empty(_meshRequests.Queued);
            Load(neighbor);
        }
        _meshes.Remesh(Origin);
        Assert.Equal(Origin, Assert.Single(_meshRequests.Queued).Key);
    }

    [Fact]
    public void AnEditRefreshesTheLoadedFarChunksAroundIt()
    {
        var refresher = new FarChunkRefresher(_lifetime, _meshes, _scheduler);
        Load(new(0, 0, 0, 1));   // the parent
        Load(new(-1, 0, 0, 1));  // its border samples reach into the edited chunk
        Load(new(1, 0, 0, 1));   // too far away: chunk 0 is not beside its edge
        Load(new(0, 0, 0, 2));
        lock (_lifetime.Gate) refresher.RefreshAbove(Origin);
        Assert.Equal(3, _scheduler.PriorityQueueDepths.Background);

        lock (_lifetime.Gate) refresher.RefreshAbove(new(0, 0, 0, 1));
        Assert.Equal(3, _scheduler.PriorityQueueDepths.Background);
    }

    [Fact]
    public void RebuiltFarDataReplacesOnlyTheDataItWasMadeFor()
    {
        var refresher = new FarChunkRefresher(_lifetime, _meshes, _scheduler);
        var coord = new ChunkCoord(0, 0, 0, 1);
        var old = Load(coord);
        var first = new ChunkData(coord);
        Assert.True(refresher.Replace(coord, old, first));
        Assert.False(refresher.Replace(coord, old, new ChunkData(coord)));
        Assert.Same(first, _lifetime.Data[coord]);
    }

    [Fact]
    public void EditsAreShownToFarTerrainAndSavedOnce()
    {
        string directory = Path.Combine(Path.GetTempPath(), "edwincraft-edits-" + Guid.NewGuid().ToString("N"));
        using var registry = new BlockRegistry();
        registry.InitializeHeadless();
        try
        {
            using var store = new ChunkStore(directory, registry);
            var edits = new EditedChunks(_lifetime);
            var data = Load(Origin);
            Assert.Null(edits.Edited(Origin));

            data.SetBlock(1, 2, 3, registry.GetBlockId("core:stone"));
            Assert.Same(data, edits.Edited(Origin));
            Assert.Equal(0, edits.SaveLoaded()); // no store yet

            edits.Store = store;
            Assert.False(edits.AnyWithin(new(0, 0, 0, 1)));
            Assert.Equal(1, edits.SaveLoaded());
            Assert.Equal(0, edits.SaveLoaded());
            Assert.True(edits.AnyWithin(new(0, 0, 0, 1)));

            _lifetime.Data.Clear();
            Assert.Equal(data.GetBlock(1, 2, 3), edits.Edited(Origin)!.GetBlock(1, 2, 3));
            edits.DetachStore();
            Assert.Null(edits.Edited(Origin));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
