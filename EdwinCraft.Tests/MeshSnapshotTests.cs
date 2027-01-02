using MeshDecoder = EdwinCraft.Benchmarks.Workloads.PackedFaceDecoder;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

public class MeshSnapshotTests : EngineTestBase
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task CenterAndNeighborEditsCannotChangeAnInFlightMesh(int lod, bool remove)
    {
        var coord = new ChunkCoord(0, 0, 0, (byte)lod);
        var center = AddChunk(coord);
        var neighbor = AddChunk(new(1, 0, 0, (byte)lod));
        center.SetBlock(15, 8, 8, Stone);
        if (remove)
        {
            center.SetBlock(8, 8, 8, Stone);
            neighbor.SetBlock(0, 8, 8, Stone);
        }
        using var expected = CreateMesher(lod, coord, center);
        byte[] expectedVertices = MeshDecoder.Vertices(expected);
        uint[] expectedIndices = MeshDecoder.Indices(expected);
        using var captured = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        void HoldBuild()
        {
            captured.Set();
            if (!resume.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)) throw new TimeoutException("Snapshot test did not release mesh worker.");
        }
        // On a thread of its own: tests that run beside this one may keep the whole thread pool busy for seconds.
        Task<BaseMesher> build = Task.Factory.StartNew<BaseMesher>(() => lod switch
        {
            0 => new Lod0Mesher(coord, center, Provider, Session.BlockRegistry, HoldBuild),
            1 => new Lod1Mesher(coord, center, Provider, Session.BlockRegistry, HoldBuild),
            _ => new Lod2Mesher(coord, center, Provider, Session.BlockRegistry, HoldBuild)
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.True(captured.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            ushort edited = remove ? (ushort)0 : Stone;
            center.SetBlock(8, 8, 8, edited);
            neighbor.SetBlockSafe(0, 8, 8, edited);
        }
        finally { resume.Set(); }
        using var held = await build.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Same(center, held.SourceChunkData);
        Assert.Equal(expectedVertices, MeshDecoder.Vertices(held));
        Assert.Equal(expectedIndices, MeshDecoder.Indices(held));
        using var fresh = CreateMesher(lod, coord, center);
        Assert.NotEqual(expectedVertices, MeshDecoder.Vertices(fresh));
    }

    [Fact]
    public void SnapshotRemainsStableAcrossBulkEditsAndNewSnapshotsSeeAllChanges()
    {
        var chunk = new ChunkData(new(0, 0, 0, 0));
        Assert.Null(chunk.Blocks);
        chunk.SetBlock(0, 0, 0, Stone);
        var first = chunk.Blocks!;
        Parallel.For(0, 16, x =>
        {
            for (int y = 0; y < 16; y++)
            for (int z = 0; z < 16; z++) chunk.SetBlockSafe(x, y, z, Stone);
        });
        Assert.Equal(1, first.Count(id => id == Stone));
        var second = chunk.Blocks!;
        Assert.NotSame(first, second);
        Assert.All(second, id => Assert.Equal(Stone, id));
        Assert.Same(second, chunk.Blocks);
        chunk.SetBlock(0, 0, 0, 0);
        Assert.Equal(Stone, second[0]);
        Assert.Equal(0, chunk.GetBlock(0, 0, 0));
    }
}
