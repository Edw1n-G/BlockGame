using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

public class StaleUploadTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void QueuedMeshIsRejectedAfterSourceEditEvenAfterEarlyValidation(int lod)
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var coord = new ChunkCoord(0, 0, 0, (byte)lod);
        var data = WithABlock(coord);
        provider.Chunkdata[coord] = data;
        var mesh = TestHelpers.CreateMesher(session, lod, coord, data);
        provider.UploadQueue.Enqueue(mesh);
        Assert.True(provider.IsUploadCurrent(mesh));
        data.SetBlock(1, 1, 1, session.BlockRegistry.GetBlockId("core:stone"));
        Assert.True(provider.UploadQueue.TryDequeue(out var queued));
        Assert.False(provider.IsUploadCurrent(queued!));
        Assert.False(provider.AcceptUpload(queued!));
        Assert.Empty(provider.LoadedChunks);
        mesh.Dispose();
        Assert.Single(provider.FaceListPool);
        var fresh = TestHelpers.CreateMesher(session, lod, coord, data);
        Assert.True(provider.AcceptUpload(fresh));
    }

    [Fact]
    public void BoundaryEditInvalidatesNeighborUploadWithoutChangingNeighborData()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var data = WithABlock(Coord);
        provider.Chunkdata[Coord] = data;
        provider.Chunkdata[new(1, 0, 0, 0)] = new ChunkData(new(1, 0, 0, 0));
        var mesh = TestHelpers.CreateMesher(session, 0, Coord, data);
        Assert.True(provider.IsUploadCurrent(mesh));
        Assert.True(provider.ModifyBlock(16, 1, 1, session.BlockRegistry.GetBlockId("core:stone")));
        Assert.Equal(0, data.GetBlock(15, 1, 1));
        Assert.False(provider.IsUploadCurrent(mesh));
        Assert.False(provider.AcceptUpload(mesh));
    }

    private static readonly ChunkCoord Coord = new(0, 0, 0, 0);

    [Fact]
    public void OldMeshPublishedAfterReload_IsRejectedAndBuffersReturnedOnce()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var oldData = WithABlock(Coord);
        provider.Chunkdata[Coord] = oldData;
        var oldMesh = TestHelpers.CreateMesher(session, 0, Coord, oldData);
        Assert.True(provider.IsUploadCurrent(oldMesh)); // Renderer has passed its early check.

        provider.UnloadChunk(Coord);
        var newData = new ChunkData(Coord);
        provider.Chunkdata[Coord] = newData;

        Assert.False(provider.AcceptUpload(oldMesh));
        Assert.False(provider.LoadedChunks.ContainsKey(Coord));
        Assert.Single(provider.FaceListPool);
        oldMesh.Dispose();
        Assert.Single(provider.FaceListPool);

        var newMesh = TestHelpers.CreateMesher(session, 0, Coord, newData);
        Assert.True(provider.AcceptUpload(newMesh));
        Assert.Same(newMesh, provider.LoadedChunks[Coord]);
    }

    [Fact]
    public void UploadAcceptedBeforeUnload_IsRemovedBeforeReload()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var oldData = WithABlock(Coord);
        provider.Chunkdata[Coord] = oldData;
        var oldMesh = TestHelpers.CreateMesher(session, 0, Coord, oldData);
        Assert.True(provider.AcceptUpload(oldMesh));

        provider.UnloadChunk(Coord);
        provider.Chunkdata[Coord] = new ChunkData(Coord);
        Assert.False(provider.LoadedChunks.ContainsKey(Coord));
        Assert.Same(oldMesh, Assert.Single(provider.UnloadQueue));
        Assert.True(provider.UnloadQueue.TryDequeue(out var retired));
        retired.Dispose();
        retired.Dispose();
        Assert.Single(provider.FaceListPool);
    }

    [Fact]
    public void OldGenerationCannotPublishAfterUnloadAndNewRequest()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        long first = Assert.IsType<long>(provider.BeginChunkRequest(Coord));
        provider.UnloadChunk(Coord);
        long second = Assert.IsType<long>(provider.BeginChunkRequest(Coord));
        Assert.NotEqual(first, second);

        Assert.False(provider.TryPublishChunkData(Coord, first, new ChunkData(Coord)));
        provider.CompleteChunkRequest(Coord, first);
        Assert.False(provider.Chunkdata.ContainsKey(Coord));
        var currentData = new ChunkData(Coord);
        Assert.True(provider.TryPublishChunkData(Coord, second, currentData));
        Assert.Same(currentData, provider.Chunkdata[Coord]);
    }

    [Fact]
    public async Task UnloadRacingWithPublication_NeverInstallsOldMeshIntoNewLifetime()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var oldData = WithABlock(Coord);
        provider.Chunkdata[Coord] = oldData;
        var oldMesh = TestHelpers.CreateMesher(session, 0, Coord, oldData);
        using var start = new ManualResetEventSlim();

        var publish = Task.Run(() => { start.Wait(); provider.AcceptUpload(oldMesh); });
        var reload = Task.Run(() =>
        {
            start.Wait();
            provider.UnloadChunk(Coord);
            provider.Chunkdata[Coord] = new ChunkData(Coord);
        });
        start.Set();
        await Task.WhenAll(publish, reload).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(provider.LoadedChunks.ContainsKey(Coord));
        Assert.True(provider.GetRenderSnapshot().IsEmpty);
        while (provider.UnloadQueue.TryDequeue(out var mesh)) mesh.Dispose();
        oldMesh.Dispose();
        Assert.Single(provider.FaceListPool);
    }

    // So that its mesh has a face and takes a list from the pool.
    private static ChunkData WithABlock(ChunkCoord coord)
    {
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[0] = 1;
        return new(coord, blocks);
    }
}
