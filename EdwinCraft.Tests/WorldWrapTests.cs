using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Selection;
using System.Numerics;

namespace EdwinCraft.Tests;

// WorldWrap is process-wide (ChunkCoord canonicalizes in its constructor), so these tests must not
// run while other tests build chunk coordinates.
[CollectionDefinition(nameof(WorldWrapTests), DisableParallelization = true)]
public sealed class WorldWrapCollection;

[Collection(nameof(WorldWrapTests))]
public sealed class WorldWrapTests : IDisposable
{
    private const int MapSize = 20; // period 40 chunks = 640 blocks, half 320 blocks
    private const int Half = 320;

    public WorldWrapTests() => WorldWrap.Configure(MapSize);
    public void Dispose() => WorldWrap.Disable();

    [Fact]
    public void FarLevelsThatDoNotTileThePeriodAreLeftOut()
    {
        // Period 40 chunks: whole LOD3 chunks (8 LOD0 chunks) fit, LOD4 chunks (16) do not.
        var tree = new LodTree(new GameSettings { RenderDistance = 5, VerticalRenderDistance = 5, Lod1Distance = 4 });
        Assert.Equal(3, tree.Top);
        // Half the circumference is the farthest terrain there is.
        Assert.Equal(Half, tree.ViewDistance);
        // Around the whole planet, no root is requested twice.
        var requests = new List<LodRequest>();
        tree.CollectRequests(new Vector3(300, 0, -310), _ => null, requests);
        Assert.Equal(requests.Count, requests.Distinct().Count());
        Assert.Equal(25, requests.Select(r => (r.Node.X, r.Node.Z)).Distinct().Count());
    }

    [Fact]
    public void NoChunkLargerThanTheWorldIsLookedFor()
    {
        // Every server world without a planet is smaller than the coarsest chunks.
        Assert.False(WorldWrap.HasLevel(GameSettings.MaxLodLevels));
        Assert.Null(SolidParts.Find(new ChunkCoord(3, 1, -4, 0), _ => null));
    }

    [Fact]
    public void ANewWorldIsLargeEnoughForTheLongestViewDistance()
    {
        WorldWrap.Configure(GameSettings.DefaultMapSize);
        var tree = new LodTree(new GameSettings());
        Assert.Equal((6, 8192f), (tree.Top, tree.ViewDistance));
        // Worlds from before keep their size and see half way around.
        WorldWrap.Configure(GameSettings.LegacyMapSize);
        Assert.Equal(1600, new LodTree(new GameSettings()).ViewDistance);
    }

    [Fact]
    public void Period_IsTheMapWidth_RoundedForCoarseLods()
    {
        Assert.Equal(200, WorldWrap.PeriodForMapSize(100));
        Assert.Equal(208, WorldWrap.PeriodForMapSize(101));
        Assert.Equal(40, WorldWrap.PeriodChunks);
        Assert.Equal(640, WorldWrap.PeriodBlocks);
    }

    [Theory]
    [InlineData(20, 0, -20)]
    [InlineData(19, 0, 19)]
    [InlineData(-21, 0, 19)]
    [InlineData(45, 0, 5)]
    [InlineData(10, 1, -10)]
    [InlineData(-11, 1, 9)]
    public void ChunkCoord_IsCanonical(int x, int lod, int expected)
    {
        var coord = new ChunkCoord(x, 3, x, (byte)lod);
        Assert.Equal(expected, coord.X);
        Assert.Equal(expected, coord.Z);
        Assert.Equal(3, coord.Y); // Y never wraps
    }

    [Fact]
    public void WorldToChunkCoord_PastTheBorder_IsTheChunkOnTheOtherSide()
    {
        Assert.Equal(new ChunkCoord(-20, 0, 0, 0), ChunkData.WorldToChunkCoord(Half, 0, 0));
        Assert.Equal(new ChunkCoord(19, 0, 0, 0), ChunkData.WorldToChunkCoord(-Half - 1, 0, 0));
    }

    [Fact]
    public void Positions_WrapToTheOppositeSide()
    {
        Assert.Equal(-Half + 0.5f, WorldWrap.Position(Half + 0.5f));
        Assert.Equal(Half - 0.25f, WorldWrap.Position(-Half - 0.25f));
        Assert.Equal(new Vector3(-Half + 1, 50, 7), WorldWrap.Position(new Vector3(Half + 1, 50, 7)));
        Assert.Equal(-Half, WorldWrap.Position(Half));
        // The copy of the far side drawn next to a player at the border.
        Assert.Equal(Half + 8, WorldWrap.NearestImage(-Half + 8, Half - 4));
    }

    [Fact]
    public void Edits_PastTheBorder_ChangeTheCanonicalChunk()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, MapSize = MapSize });
        var coord = new ChunkCoord(-20, 0, 0, 0);
        session.ChunkProvider.Chunkdata[coord] = new ChunkData(coord);
        ushort stone = session.BlockRegistry.GetBlockId("core:stone");

        Assert.True(session.World.SetBlock(Half + 3, 4, 5, stone));

        Assert.Equal(stone, session.World.GetBlockAt(-Half + 3, 4, 5));
        Assert.Equal(stone, session.ChunkProvider.Chunkdata[coord].GetBlock(3, 4, 5));
    }

    [Fact]
    public void Density_ContinuedPastTheBorder_EqualsTheOtherSide()
    {
        using var session = new EngineSession(new GameSettings { Seed = 3, MapSize = MapSize });
        var generator = session.TerrainGenerator;
        const int count = 16 * 17 * 16;
        var beyond = new float[count];
        var otherSide = new float[count];

        generator.FillDensity(beyond, Half, -16, -Half + 32, 1);
        generator.FillDensity(otherSide, -Half, -16, -Half + 32, 1);

        Assert.Equal(otherSide, beyond);
    }

    [Fact]
    public void Density_HasNoStepAtTheBorder()
    {
        using var session = new EngineSession(new GameSettings { Seed = 5, MapSize = MapSize });
        var generator = session.TerrainGenerator;
        const int count = 16 * 17 * 16;
        var last = new float[count];  // blocks Half-16 .. Half-1
        var first = new float[count]; // blocks -Half .. -Half+15
        generator.FillDensity(last, Half - 16, -16, 0, 1);
        generator.FillDensity(first, -Half, -16, 0, 1);

        float across = 0, inside = 0;
        for (int z = 0; z < 16; z++)
        for (int y = 0; y < 17; y++)
        {
            int row = y * 16 + z * 16 * 17;
            across = Math.Max(across, Math.Abs(last[row + 15] - first[row]));
            inside = Math.Max(inside, Math.Abs(first[row + 1] - first[row]));
            inside = Math.Max(inside, Math.Abs(last[row + 15] - last[row + 14]));
        }
        // A step across the border no bigger than ordinary neighbour differences (with slack for
        // the blend's slope): without blending the two sides are unrelated samples of the graph.
        Assert.True(across <= inside * 3 + 1e-4f, $"across {across}, inside {inside}");
    }

    [Fact]
    public void GeneratedTerrain_IsTheSame_ForEveryCopyOfAChunk()
    {
        using var session = new EngineSession(new GameSettings { Seed = 9, MapSize = MapSize });
        var a = session.TerrainGenerator.GenerateChunk(new ChunkCoord(19, 0, 2, 0));
        var b = session.TerrainGenerator.GenerateChunk(new ChunkCoord(-21, 0, 42, 0));
        Assert.Equal(a.Coord, b.Coord);
        Assert.Equal(a.Blocks, b.Blocks);
    }

    [Fact]
    public void Selection_CrossingTheBorder_IsAOneChunkMove()
    {
        var plan = new ChunkSelectionPlan();
        Assert.True(plan.TryBuild(null, new ChunkCoord(19, 0, 0, 0), 5, 3));
        var previous = plan.Target;
        int full = plan.Added.Count;

        Assert.True(plan.TryBuild(previous, new ChunkCoord(20, 0, 0, 0), 5, 3));

        Assert.True(plan.Added.Count < full / 4, $"added {plan.Added.Count} of {full}");
        Assert.Equal(plan.Added.Count, plan.Removed.Count);
        Assert.All(plan.Added, c => Assert.InRange(c.X, -20, 19));
    }

    [Fact]
    public void SelectionDelta_MatchesReference_OnAWrappedWorld()
    {
        var random = new Random(0x7A3);
        var plan = new ChunkSelectionPlan(); ChunkSelectionRegion? previous = null;
        var active = new HashSet<ChunkCoord>();
        for (int step = 0; step < 60; step++)
        {
            var center = new ChunkCoord(random.Next(-25, 25), random.Next(-5, 5), random.Next(-25, 25), 0);
            int h = random.Next(0, WorldWrap.ClampRadius(12, 0) + 1), v = random.Next(0, 6);
            var expected = SelectionReference.Calculate(center, h, v);
            Assert.True(plan.TryBuild(previous, center, h, v));
            Assert.Equal(plan.Added.Count, plan.Added.Distinct().Count());
            Assert.True(expected.Except(active).ToHashSet().SetEquals(plan.Added));
            Assert.True(active.Except(expected).ToHashSet().SetEquals(plan.Removed));
            active.UnionWith(plan.Added); active.ExceptWith(plan.Removed); previous = plan.Target;
        }
    }

    [Fact]
    public void LodTree_ParentsAndChildren_StayCanonical()
    {
        var parent = LodTree.ParentOf(new ChunkCoord(-20, 0, 19, 0), 1);
        Assert.Equal(new ChunkCoord(-10, 0, 9, 1), parent);
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodTree.Children(new ChunkCoord(-10, 0, 9, 1), children);
        foreach (var child in children) Assert.InRange(child.X, -20, 19);
    }

    [Fact]
    public void NodesAcrossTheBorder_AreNear()
    {
        // Camera in the last chunk before +X; LOD1 chunk -10 begins just beyond the border.
        Assert.Equal(8, LodTree.Distance(new ChunkCoord(-10, 0, 0, 1), new Vector3(Half - 8, 5, 5)), 0.01f);
    }

    [Fact]
    public void BlendWeight_RisesToOneAtTheBorder()
    {
        Assert.Equal(0, WorldWrap.BlendWeight(0));
        Assert.Equal(0, WorldWrap.BlendWeight(Half - WorldWrap.BlendBlocks));
        Assert.InRange(WorldWrap.BlendWeight(Half - 1), 0.9f, 1f);
        Assert.Equal(1, WorldWrap.BlendWeight(Half));
        Assert.Equal(0, WorldWrap.BlendWeight(-Half));
    }
}
