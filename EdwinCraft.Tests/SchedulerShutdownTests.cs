using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

public class SchedulerShutdownTests
{
    private sealed class TestJob(Action<JobContext> execute, Action? discarded = null) : IJob
    {
        public void Execute(JobContext context) => execute(context);
        public void Discard(JobContext? context) => discarded?.Invoke();
    }

    [Fact]
    public async Task Stop_DiscardsQueuedJobs_AndWaitsForInFlightWork()
    {
        using var session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance, new GameSettings(), startJobScheduler: true, workerCores: 1));
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int ran = 0, discarded = 0;
        session.JobScheduler.Enqueue(new TestJob(_ => { entered.Set(); release.Wait(); }), JobPriority.Streaming);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            session.JobScheduler.Enqueue(new TestJob(_ => Interlocked.Increment(ref ran), () => Interlocked.Increment(ref discarded)), JobPriority.Streaming);
            Assert.False(session.JobScheduler.Stop(TimeSpan.FromMilliseconds(50)));
            Assert.Equal(1, discarded);
            Assert.False(session.JobScheduler.Enqueue(new TestJob(_ => { }), JobPriority.Streaming));
            Assert.Equal(0, ran);
        }
        finally { release.Set(); }
        Assert.True(await Task.Run(() => session.JobScheduler.Stop(TimeSpan.FromSeconds(5))));
        Assert.True(session.JobScheduler.Stop());
    }

    [Fact]
    public void OldMeshRequest_CannotRemoveNewMarker()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var coord = new ChunkCoord(0, 0, 0, 0);
        provider.QueueMesh(coord);
        Assert.True(provider.PendingMeshRequests.TryDequeue(out var old));
        provider.UnloadChunk(coord);
        provider.QueueMesh(coord);
        Assert.True(provider.PendingMeshRequests.TryDequeue(out var current));
        Assert.NotEqual(old.Generation, current.Generation);
        new MeshGenerateJob(old, provider).Discard(null);
        Assert.Equal(current.Generation, provider.QueuedForMeshing[coord]);
        Assert.True(provider.CompleteMeshRequest(current));
    }

    [Fact]
    public void MissingChunk_ClearsItsRequestMarker()
    {
        using var session = new EngineSession(new GameSettings());
        var coord = new ChunkCoord(1, 0, 0, 0);
        session.ChunkProvider.QueueMesh(coord);
        Assert.True(session.ChunkProvider.PendingMeshRequests.TryDequeue(out var request));
        var context = new JobContext(session.TerrainGenerator, session.ChunkProvider, session.BlockRegistry);
        new MeshGenerateJob(request, session.ChunkProvider).Execute(context);
        Assert.False(session.ChunkProvider.QueuedForMeshing.ContainsKey(coord));
    }

    [Fact]
    public void FailedMesh_ClearsItsMarker()
    {
        using var session = new EngineSession(new GameSettings());
        // Above GameSettings.MaxLodLevels: no mesher exists for this level.
        var coord = new ChunkCoord(0, 0, 0, 99);
        session.ChunkProvider.Chunkdata[coord] = new ChunkData(coord);
        session.ChunkProvider.QueueMesh(coord);
        Assert.True(session.ChunkProvider.FarPendingMeshRequests.TryDequeue(out var request));
        var context = new JobContext(session.TerrainGenerator, session.ChunkProvider, session.BlockRegistry);
        Assert.Throws<InvalidOperationException>(() => new MeshGenerateJob(request, session.ChunkProvider).Execute(context));
        Assert.False(session.ChunkProvider.QueuedForMeshing.ContainsKey(coord));
    }

    [Fact]
    public void ShutdownTimeout_DoesNotDisposeProviderWhileJobRuns()
    {
        using var session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance, new GameSettings(), startJobScheduler: true, workerCores: 1));
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var coord = new ChunkCoord(0, 0, 0, 0);
        session.ChunkProvider.Chunkdata[coord] = new ChunkData(coord);
        session.JobScheduler.Enqueue(new TestJob(_ => { entered.Set(); release.Wait(); }), JobPriority.Streaming);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(session.Context.Shutdown(TimeSpan.FromMilliseconds(50)));
            Assert.True(session.ChunkProvider.Chunkdata.ContainsKey(coord));
        }
        finally { release.Set(); }
        Assert.True(session.Context.Shutdown(TimeSpan.FromSeconds(5)));
        Assert.Empty(session.ChunkProvider.Chunkdata);
    }

    [Fact]
    public async Task WorkerFailure_IsRecordedAndWorkerContinues()
    {
        using var session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance, new GameSettings(), startJobScheduler: true, workerCores: 1));
        using var finished = new ManualResetEventSlim();
        session.JobScheduler.Enqueue(new TestJob(_ => throw new InvalidOperationException("test failure")), JobPriority.Streaming);
        session.JobScheduler.Enqueue(new TestJob(_ => finished.Set()), JobPriority.Streaming);
        Assert.True(await Task.Run(() => finished.Wait(TimeSpan.FromSeconds(5))));
        Assert.Contains(session.JobScheduler.Failures, error => error is InvalidOperationException && error.Message == "test failure");
    }
}
