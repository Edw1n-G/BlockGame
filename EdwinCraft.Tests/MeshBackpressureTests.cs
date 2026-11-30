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

    private sealed class Probe(ChunkProvider provider) : IJob
    {
        public volatile bool Completed;
        public bool SawMesh;
        public void Execute(JobContext context) { SawMesh = provider.UploadQueue.Count == 1; Completed = true; }
        public void Discard(JobContext? context) { }
    }
}
