using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

public class MeshBackpressureTests
{
    [Fact]
    public void ConcurrentDispatchReservesCapacityAndStopReleasesWaitingJobs()
    {
        using var session = new EngineSession(new GameSettings { MaxChunkMeshesInRam = 3 });
        var provider = session.ChunkProvider;
        for (short i = 0; i < 20; i++) provider.QueueMesh(new(i, 0, 0, 0));
        Parallel.For(0, 20, _ => provider.RequestMeshes());
        Assert.Equal(3, provider.MeshJobsInFlight);
        Assert.Equal(3, session.Context.JobScheduler.QueueDepths.Mesh);
        Assert.Equal(new JobQueueDepths(0,3,0,0), session.JobScheduler.PriorityQueueDepths);
        Assert.Equal(17, provider.PendingMeshRequests.Count);
        Assert.True(session.Context.JobScheduler.Stop());
        Assert.Equal(0, provider.MeshJobsInFlight);
        provider.RequestMeshes();
        Assert.Equal(0, provider.MeshJobsInFlight);
        Assert.Empty(provider.PendingMeshRequests);
        Assert.Empty(provider.QueuedForMeshing);
    }

    [Fact]
    public void FarMeshesWaitForNearOnesAndHaveTheirOwnLimit()
    {
        using var session = new EngineSession(new GameSettings { MaxChunkMeshesInRam = 1 });
        var provider = session.ChunkProvider;
        const int far = EdwinCraft.Core.Terrain.Chunks.MeshRequestCoordinator.FarLimit;
        for (short i = 0; i < far + 6; i++) provider.QueueMesh(new(i, 0, 0, 2));
        provider.QueueMesh(new(0, 0, 0, 0));
        provider.RequestMeshes();
        // The LOD0 request goes first (Interactive); far requests fill their own limit on the Streaming queue.
        Assert.Empty(provider.PendingMeshRequests);
        Assert.Equal(new JobQueueDepths(0, 1, far, 0), session.JobScheduler.PriorityQueueDepths);
        Assert.Equal(6, provider.FarPendingMeshRequests.Count);
        // Far meshes take no slot from LOD0, and the reverse.
        provider.QueueMesh(new(1, 0, 0, 0));
        provider.RequestMeshes();
        Assert.Single(provider.PendingMeshRequests);
        Assert.Equal(new JobQueueDepths(0, 1, far, 0), session.JobScheduler.PriorityQueueDepths);
        Assert.True(session.Context.JobScheduler.Stop());
        Assert.Equal(0, provider.MeshJobsInFlight);
    }

    [Fact]
    public async Task CompletedUploadsHoldCapacityUntilConsumed()
    {
        using var session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
            new GameSettings { MaxChunkMeshesInRam = 2 }, startJobScheduler: true, workerCores: 2));
        var provider = session.ChunkProvider;
        for (short i = 0; i < 5; i++)
        {
            var coord = new ChunkCoord(i, 0, 0, 0);
            provider.Chunkdata[coord] = new ChunkData(coord);
            provider.QueueMesh(coord);
        }
        provider.RequestMeshes();
        Assert.True(await TestHelpers.WaitUntil(() => provider.UploadQueue.Count == 2 && provider.MeshJobsInFlight == 0));
        provider.RequestMeshes();
        Assert.Equal(3, provider.PendingMeshRequests.Count);
        Assert.Equal(2, provider.UploadQueue.Count);
        Assert.True(provider.UploadQueue.TryDequeue(out var mesh));
        mesh.Dispose();
        provider.RequestMeshes();
        Assert.True(await TestHelpers.WaitUntil(() => provider.UploadQueue.Count == 2 && provider.MeshJobsInFlight == 0));
        Assert.Equal(2, provider.PendingMeshRequests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingDataAndFailedMeshingReleaseReservation(bool fail)
    {
        using var session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
            new GameSettings { MaxChunkMeshesInRam = 1 }, startJobScheduler: true, workerCores: 1));
        var provider = session.ChunkProvider;
        var coord = new ChunkCoord(0, 0, 0, fail ? (byte)99 : (byte)0);
        if (fail) provider.Chunkdata[coord] = new ChunkData(coord);
        provider.QueueMesh(coord);
        provider.RequestMeshes();
        Assert.True(await TestHelpers.WaitUntil(() => provider.QueuedForMeshing.IsEmpty && provider.MeshJobsInFlight == 0));
        Assert.Empty(provider.UploadQueue);
        if (fail) Assert.True(await TestHelpers.WaitUntil(() => session.Context.JobScheduler.Failures.Count == 1));
    }

    [Fact]
    public async Task MeshJobsRunBeforePendingGenerationPriorityWork()
    {
        using var session = new EngineSession(new GameSettings());
        var coord = new ChunkCoord(0, 0, 0, 0);
        session.ChunkProvider.Chunkdata[coord] = new ChunkData(coord);
        var probe = new Probe(session.ChunkProvider);
        session.Context.JobScheduler.Enqueue(probe, JobPriority.Streaming);
        session.ChunkProvider.QueueMesh(coord);
        session.ChunkProvider.RequestMeshes();
        session.Context.JobScheduler.Start(1, new JobContext(session.TerrainGenerator, session.ChunkProvider, session.BlockRegistry));
        Assert.True(await TestHelpers.WaitUntil(() => probe.Completed));
        Assert.True(probe.SawMesh);
    }

    [Fact]
    public void BlockEditRemeshSkipsTheStreamingBacklogAndTheRamLimit()
    {
        using var session = new EngineSession(new GameSettings { MaxChunkMeshesInRam = 2 });
        var provider = session.ChunkProvider;
        for (short x = -1; x <= 1; x++)
        for (short y = -1; y <= 1; y++)
        for (short z = -1; z <= 1; z++)
            provider.Chunkdata[new(x, y, z, 0)] = new ChunkData(new(x, y, z, 0));
        // A streaming backlog that already fills the RAM limit.
        for (short i = 10; i < 30; i++) provider.QueueMesh(new(i, 0, 0, 0));
        provider.RequestMeshes();
        Assert.Equal(2, provider.MeshJobsInFlight);

        ushort stone = session.BlockRegistry.GetBlockId("core:stone");
        Assert.True(provider.ModifyBlock(8, 8, 8, stone));

        Assert.Equal(3, provider.MeshJobsInFlight);
        Assert.Equal(new JobQueueDepths(1, 2, 0, 0), session.JobScheduler.PriorityQueueDepths);
        Assert.Equal(18, provider.PendingMeshRequests.Count);
        Assert.Empty(provider.UrgentMeshRequests);
    }

    [Fact]
    public async Task StreamingRemeshDoesNotDemoteAPendingEdit()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var origin = new ChunkCoord(0, 0, 0, 0);
        for (short x = -1; x <= 1; x++)
        for (short y = -1; y <= 1; y++)
        for (short z = -1; z <= 1; z++)
            provider.Chunkdata[new(x, y, z, 0)] = new ChunkData(new(x, y, z, 0));
        ushort stone = session.BlockRegistry.GetBlockId("core:stone");
        Assert.True(provider.ModifyBlock(8, 8, 8, stone));
        // A neighbour arriving re-queues the chunk before its edit mesh is built.
        provider.RemeshChunk(origin);
        Assert.Empty(provider.PendingMeshRequests);

        session.JobScheduler.Start(1, new JobContext(session.TerrainGenerator, provider, session.BlockRegistry));
        provider.RequestMeshes();
        Assert.True(await TestHelpers.WaitUntil(() => provider.QueuedForMeshing.IsEmpty && provider.MeshJobsInFlight == 0));
        Assert.True(provider.UrgentUploadQueue.TryDequeue(out var mesh));
        Assert.False(mesh!.IsEmpty);
        mesh.Dispose();
        Assert.Empty(provider.UploadQueue);

        // Once built, the chunk's next streaming remesh is ordinary again.
        provider.RemeshChunk(origin);
        Assert.Single(provider.PendingMeshRequests);
    }

    private sealed class Probe(ChunkProvider provider) : IJob
    {
        public volatile bool Completed;
        public bool SawMesh;
        public void Execute(JobContext context) { SawMesh = provider.UploadQueue.Count == 1; Completed = true; }
        public void Discard(JobContext? context) { }
    }
}
