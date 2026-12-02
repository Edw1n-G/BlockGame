using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

public class ChunkDrawListTests
{
    [Fact]
    public void SortUsesNearestChunkBoundsAndKeepsEqualDepthInSubmissionOrder()
    {
        using var session = new EngineSession();
        var farCoord = new ChunkCoord(0, 0, -3, 0);
        var coarseCoord = new ChunkCoord(-1, 0, -1, 1);
        var fineCoord = new ChunkCoord(0, 0, -1, 0);
        using var far = TestHelpers.CreateMesher(session, 0, farCoord, new ChunkData(farCoord));
        using var coarse = TestHelpers.CreateMesher(session, 1, coarseCoord, new ChunkData(coarseCoord));
        using var fine = TestHelpers.CreateMesher(session, 0, fineCoord, new ChunkData(fineCoord));
        var list = new ChunkDrawList();

        list.Begin(-Vector3.UnitZ);
        list.Add(far, false);
        list.Add(coarse, true);
        list.Add(fine, false);

        var forward = list.Sort();
        Assert.Same(coarse, forward[0].Chunk);
        Assert.True(forward[0].InTarget);
        Assert.Same(fine, forward[1].Chunk);
        Assert.Same(far, forward[2].Chunk);

        list.Begin(Vector3.UnitZ);
        list.Add(fine, false);
        list.Add(far, false);

        var reverse = list.Sort();
        Assert.Equal(2, reverse.Length);
        Assert.Same(far, reverse[0].Chunk);
        Assert.Same(fine, reverse[1].Chunk);
    }
}
