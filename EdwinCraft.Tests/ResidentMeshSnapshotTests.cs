using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

public class ResidentMeshSnapshotTests
{
    [Fact]
    public void SnapshotRefreshesAfterRemovalAndReplacement()
    {
        using var session = new EngineSession(new GameSettings());
        var provider = session.ChunkProvider;
        var firstCoord = new ChunkCoord(0, 0, 0, 0);
        var lastCoord = new ChunkCoord(1, 0, 0, 0);
        Assert.Empty(provider.LoadedChunks.Keys);
        Assert.Empty(provider.GetLoadedChunks());
        var firstMesh = Publish(firstCoord);
        var lastMesh = Publish(lastCoord);

        var frame = provider.GetRenderSnapshot();
        Assert.Equal(2, frame.Length);
        Assert.Same(firstMesh, frame[0]);
        Assert.Same(lastMesh, frame[1]);
        Assert.True(lastMesh.IsEmpty);
        Assert.True(frame == provider.GetRenderSnapshot());

        provider.UnloadChunk(firstCoord);
        var replacement = TestHelpers.CreateMesher(session, 0, lastCoord, provider.Chunkdata[lastCoord]);
        Assert.True(provider.AcceptUpload(replacement));

        // The current frame can finish before the renderer drains the retirement queue.
        Assert.Same(firstMesh, frame[0]);
        Assert.Same(lastMesh, frame[1]);
        var nextFrame = provider.GetRenderSnapshot();
        Assert.Equal(1, nextFrame.Length);
        Assert.Same(replacement, nextFrame[0]);
        Assert.Equal(lastCoord, Assert.Single(provider.LoadedChunks.Keys));
        Assert.Same(replacement, Assert.Single(provider.GetLoadedChunks()));
        Assert.Equal(new[] { firstMesh, lastMesh }, provider.UnloadQueue.ToArray());

        provider.UnloadChunk(lastCoord);
        Assert.True(provider.GetRenderSnapshot().IsEmpty);

        BaseMesher Publish(ChunkCoord coord)
        {
            var data = new ChunkData(coord);
            provider.Chunkdata[coord] = data;
            var mesh = TestHelpers.CreateMesher(session, 0, coord, data);
            Assert.True(provider.AcceptUpload(mesh));
            return mesh;
        }
    }
}
