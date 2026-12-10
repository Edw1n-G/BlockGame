using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

/// <summary>
/// Tests that run real worker threads (generation and meshing jobs). Everything is awaited with
/// <see cref="TestHelpers.WaitUntil"/> rather than fixed sleeps. Run with
/// <c>--filter-not-trait "Category=Threaded"</c> to skip them.
/// </summary>
[Trait("Category", "Threaded")]
public class SchedulerMeshingTests
{
    private static readonly ChunkCoord Origin = new(0, 0, 0, 0);

    private static EngineSession StartSession(int seed)
        => new(new EngineContext(NullChunkGpuMeshFactory.Instance, new GameSettings { Seed = seed }, startJobScheduler: true, workerCores: 2));

    private static void QueueMeshing(EngineSession session, ChunkCoord coord)
    {
        ushort stone = session.BlockRegistry.GetBlockId("core:stone");
        session.ChunkProvider.Chunkdata[coord] = new ChunkData(coord, TestHelpers.FloorBlocks(stone));
        session.ChunkProvider.QueueMesh(coord);
        session.ChunkProvider.RequestMeshes();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task WorkerThreads_MeshQueuedChunks_InTwoConcurrentSessions(int lod)
    {
        using var a = StartSession(1);
        using var b = StartSession(2);

        var coord = new ChunkCoord(0, 0, 0, (byte)lod);
        QueueMeshing(a, coord);
        QueueMeshing(b, coord);

        // Far-terrain meshes (LOD 1 and up) go to their own upload queue.
        var uploadsA = lod == 0 ? a.ChunkProvider.UploadQueue : a.ChunkProvider.FarUploadQueue;
        var uploadsB = lod == 0 ? b.ChunkProvider.UploadQueue : b.ChunkProvider.FarUploadQueue;
        Assert.True(await TestHelpers.WaitUntil(() => uploadsA.Count == 1 && a.ChunkProvider.QueuedForMeshing.IsEmpty),
            "Session A never produced its mesh.");
        Assert.True(await TestHelpers.WaitUntil(() => uploadsB.Count == 1 && b.ChunkProvider.QueuedForMeshing.IsEmpty),
            "Session B never produced its mesh.");

        var meshA = Assert.Single(uploadsA);
        var meshB = Assert.Single(uploadsB);
        Assert.Equal(coord, meshA.ChunkPosition);
        Assert.Equal(coord, meshB.ChunkPosition);
        Type expectedType = lod switch { 0 => typeof(Lod0Mesher), 1 => typeof(Lod1Mesher), _ => typeof(Lod2Mesher) };
        Assert.Equal(expectedType, meshA.GetType());
        Assert.Equal(expectedType, meshB.GetType());
        Assert.False(meshA.IsEmpty);
        Assert.False(meshB.IsEmpty);
        // Each mesh was built against its own session's provider, never the other one's.
        Assert.Same(a.ChunkProvider, meshA.Provider);
        Assert.Same(b.ChunkProvider, meshB.Provider);
    }

    [Fact]
    public async Task MeshRequests_ForChunksThatWereUnloaded_ProduceNothing()
    {
        using var session = StartSession(1);
        session.ChunkProvider.QueueMesh(Origin); // no chunk data exists for it

        session.ChunkProvider.RequestMeshes();

        Assert.True(await TestHelpers.WaitUntil(() => !session.ChunkProvider.QueuedForMeshing.ContainsKey(Origin)));
        Assert.Empty(session.ChunkProvider.UploadQueue);
    }

    [Fact]
    public async Task RequestChunk_GeneratesTheChunkOnAWorkerThread()
    {
        using var session = StartSession(1);
        var coord = new ChunkCoord(2, 0, -3, 0);

        session.ChunkProvider.RequestChunk(coord);

        Assert.True(await TestHelpers.WaitUntil(() => session.ChunkProvider.Chunkdata.ContainsKey(coord)));
        Assert.Equal(coord, session.ChunkProvider.Chunkdata[coord].Coord);
    }

    [Fact]
    public async Task AChunk_IsQueuedForMeshing_OnlyOnceAll26NeighboursExist()
    {
        using var session = StartSession(1);
        var center = new ChunkCoord(0, 0, 0, 0);
        var corner = new ChunkCoord(-1, -1, -1, 0);

        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            session.ChunkProvider.RequestChunk(new ChunkCoord(x, y, z, 0));
        }

        Assert.True(await TestHelpers.WaitUntil(() => session.ChunkProvider.Chunkdata.Count == 27),
            "Not all 27 chunks were generated.");
        Assert.True(await TestHelpers.WaitUntil(() => session.ChunkProvider.PendingMeshRequests.Any(r => r.Coord == center)),
            "The centre chunk (all neighbours present) was never queued for meshing.");

        // Every other chunk is missing some of its neighbours, so only the centre may be queued.
        // Two generation jobs can both see the centre become ready and queue it; the newer request
        // supersedes the older one (MeshRequestCoordinator generations), so duplicates are allowed.
        Assert.DoesNotContain(session.ChunkProvider.PendingMeshRequests, r => r.Coord == corner);
        Assert.All(session.ChunkProvider.PendingMeshRequests, r => Assert.Equal(center, r.Coord));
    }

    [Fact]
    public async Task GeneratedChunks_CanBeMeshedEndToEnd()
    {
        using var session = StartSession(1);
        var center = new ChunkCoord(0, 0, 0, 0);

        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            session.ChunkProvider.RequestChunk(new ChunkCoord(x, y, z, 0));
        }

        Assert.True(await TestHelpers.WaitUntil(() => session.ChunkProvider.PendingMeshRequests.Any(r => r.Coord == center)));

        session.ChunkProvider.RequestMeshes();

        Assert.True(await TestHelpers.WaitUntil(() => session.ChunkProvider.UploadQueue.Count == 1),
            "The queued centre chunk was never meshed.");
        var mesh = Assert.Single(session.ChunkProvider.UploadQueue);
        Assert.Equal(center, mesh.ChunkPosition);
    }
    [Fact]
    public void SchedulerQueueCountersResetWhenWaitingJobsAreDiscarded()
    {
        var scheduler = new EdwinCraft.Core.Jobs.JobScheduler();
        using var provider = new EdwinCraft.Core.Terrain.Chunks.ChunkProvider(EdwinCraft.Core.Terrain.Chunks.NullChunkGpuMeshFactory.Instance);
        scheduler.Enqueue(new EdwinCraft.Core.Jobs.ChunkLoadOrGenerateJob(new(0,0,0,0), 1), JobPriority.Streaming);
        scheduler.Enqueue(new EdwinCraft.Core.Jobs.MeshGenerateJob(new(new(0,0,0,0), 1), provider), JobPriority.Interactive);
        Assert.Equal((1,1), scheduler.QueueDepths);
        Assert.True(scheduler.Stop());
        Assert.Equal((0,0), scheduler.QueueDepths);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BlockEditDuringHeldMeshBuildSupersedesItsResult(bool remove)
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            var coord = new ChunkCoord(x, y, z, 0);
            provider.Chunkdata[coord] = new ChunkData(coord);
        }
        ushort stone = session.BlockRegistry.GetBlockId("core:stone");
        var data = provider.Chunkdata[Origin];
        if (remove) data.SetBlock(8, 8, 8, stone);
        provider.QueueMesh(Origin);
        Assert.True(provider.PendingMeshRequests.TryDequeue(out var request));
        using var built = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        BaseMesher? stale = null;
        var context = new JobContext(session.TerrainGenerator, provider, session.BlockRegistry);
        var job = new MeshGenerateJob(request, provider)
        {
            BeforePublish = mesh => { stale = mesh; built.Set(); release.Wait(); }
        };
        Task running = Task.Run(() => job.Execute(context));
        try
        {
            Assert.True(built.Wait(TimeSpan.FromSeconds(5)));
            Assert.Equal(!remove, stale!.IsEmpty);
            Assert.True(provider.ModifyBlock(8, 8, 8, remove ? (ushort)0 : stone));
            Assert.Same(data, provider.Chunkdata[Origin]);
            Assert.NotEqual(request.Generation, provider.QueuedForMeshing[Origin]);
        }
        finally { release.Set(); await running; }

        Assert.Empty(provider.UploadQueue);
        Assert.Throws<InvalidOperationException>(() => { _ = stale!.CpuFaces.Length; });
        Assert.True(provider.QueuedForMeshing.ContainsKey(Origin));
        session.JobScheduler.Start(1, context);
        provider.RequestMeshes();
        // The edit's remesh is urgent: it was dispatched by the edit itself and lands in the urgent upload queue.
        Assert.True(await TestHelpers.WaitUntil(() => provider.UrgentUploadQueue.Count == 1 && provider.MeshJobsInFlight == 0));
        Assert.Empty(provider.UploadQueue);
        Assert.True(provider.UrgentUploadQueue.TryDequeue(out var replacement));
        Assert.Equal(remove, replacement!.IsEmpty);
        replacement.UploadToGpu();
        Assert.True(provider.AcceptUpload(replacement));
        Assert.Same(replacement, provider.LoadedChunks[Origin]);
        Assert.Empty(provider.QueuedForMeshing);
    }
}
