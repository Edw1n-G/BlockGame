using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

/// <summary>A forest whose changes come from a server: a joining player gets all of them before the terrain is loaded.</summary>
public class SharedForestTests
{
    private static readonly IReadOnlyList<TreeSpecies> Species = TreeSpecies.LoadAll();
    private static readonly TreeSpecies Oak = Species.First(s => s.Name == "oak");
    private const uint Roll = 12345;

    private sealed class Meadow : IForestTerrain
    {
        public bool Loaded;
        public ushort? BlockIfLoaded(int x, int y, int z) => !Loaded ? null : y < 10 ? (ushort)1 : (ushort)0;
        public bool IsSoil(ushort block) => block == 1;
        public bool IsSolid(ushort block) => block == 1;
        public bool IsFluid(ushort block) => false;
    }

    private readonly Meadow _terrain = new();
    private readonly Forest _forest;

    // The world has one wild oak, at (3, 10, 3).
    public SharedForestTests()
    {
        GeneratedPlant[] plants = [new(3, 10, 3, Oak, 5, 1)];
        _forest = new Forest(Species, (_, _) => Biome.Meadow, _terrain, t => t == VegetationTile.Of(3, 9, 3) ? plants : []) { Shared = true };
    }

    private void Pass(float seconds, float x = 3) => _forest.Update(new Vector3(x, 12, 3), 40, 64, seconds);
    private Tree? Standing => _forest.Nearby(3, 10, 3, 0).SingleOrDefault();

    [Fact]
    public void AReplantedTreeIsAsOldAsTheServerSays_WithOnlyItsOwnCuts()
    {
        _forest.ApplyCut(3, 10, 3, 77);
        _forest.ApplyCut(3, 10, 3, 0);
        _forest.ApplyPlant(3, 10, 3, Roll);
        _forest.ApplyCut(3, 10, 3, 88);
        _forest.ApplyAge(3, 10, 3, 600);
        Pass(1);
        Assert.Null(Standing);
        _terrain.Loaded = true;
        Pass(1);
        Pass(1);
        var tree = Standing!;
        Assert.Equal([88u], tree.Removed);
        Assert.Equal(TreeGrowth.MaturityAfter(tree.Species, 603), tree.Maturity, 3);
    }

    [Fact]
    public void APlantedTreeThatWasFelledDoesNotComeBack()
    {
        _forest.ApplyCut(3, 10, 3, 0);
        _forest.ApplyPlant(3, 10, 3, Roll);
        _forest.ApplyCut(3, 10, 3, 0);
        _terrain.Loaded = true;
        Pass(1);
        Pass(1);
        Assert.Null(Standing);
    }

    [Fact]
    public void PlantedTreesGrowWhileThePlayerIsFarAway()
    {
        _terrain.Loaded = true;
        Assert.True(_forest.Plant(8, 10, 3, Roll));
        Pass(300, x: 2000);
        Pass(1);
        var tree = _forest.Nearby(8, 10, 3, 0).Single();
        Assert.Equal(TreeGrowth.MaturityAfter(tree.Species, 301), tree.Maturity, 3);
    }

    [Fact]
    public void GrowingByAgeIsAsFastAsGrowingByTheTick()
    {
        var ticked = new Forest(Species, (_, _) => Biome.Meadow, _terrain);
        _terrain.Loaded = true;
        ticked.Plant(3, 10, 3, Roll);
        var tree = ticked.Nearby(3, 10, 3, 0).Single();
        float whole = tree.Species.GrowMinutes * 60;
        for (int i = 0; i < 200; i++) ticked.Update(new Vector3(3, 12, 3), 40, 64, whole / 100);
        Assert.Equal(TreeGrowth.MaturityAfter(tree.Species, 2 * whole), tree.Maturity, 0.02f);
    }

    private bool Remembered => _forest.IsPlanted(VegetationTile.Of(3, 9, 3));

    [Fact]
    public void AnUntouchedTileIsForgottenFarAway_AndComesBackAsItWas()
    {
        _terrain.Loaded = true;
        Pass(1);
        Pass(1);
        Assert.True(_forest.IsTrunkCell(3, 11, 3));
        Pass(1, x: 200); // Not yet: at the edge it would come and go.
        Assert.True(Remembered);
        for (int lap = 1; lap <= 3; lap++)
        {
            for (int x = 1000; x < 9000; x += 200) Pass(1, x);
            Assert.False(Remembered);
            Assert.Equal((0, false), (_forest.TreeCount, _forest.IsTrunkCell(3, 11, 3)));
            Assert.True(_forest.PlantedTiles.Count < 60, _forest.PlantedTiles.Count.ToString());
            Pass(1);
            Pass(1);
            Assert.Equal((Oak, 5u), (Standing!.Species, Standing!.Seed));
            Assert.Single(_forest.ActiveRegions);
            Assert.True(_forest.IsTrunkCell(3, 11, 3));
        }
    }

    [Theory, InlineData("cut"), InlineData("felled"), InlineData("picked"), InlineData("planted"), InlineData("felled before"), InlineData("grown")]
    public void AChangedTileIsNeverForgotten(string change)
    {
        _terrain.Loaded = true;
        if (change == "felled before") _forest.ApplyCut(3, 10, 3, 0);
        Pass(1);
        if (change == "cut") _forest.ApplyCut(3, 10, 3, 77);
        if (change == "felled") _forest.ApplyCut(3, 10, 3, 0);
        if (change == "picked") _forest.Pick(Standing!, 9);
        if (change == "planted") Assert.True(_forest.Plant(8, 10, 3, Roll));
        if (change == "grown") _forest.GrowthRate = 100_000;
        Pass(1);
        Pass(1, x: 2000);
        Assert.True(Remembered);
        Pass(1);
        Assert.Equal(change is "felled" or "felled before", Standing is null);
        if (change == "cut") Assert.Equal([77u], Standing!.Removed);
        if (change == "planted") Assert.Single(_forest.Nearby(8, 10, 3, 0));
    }
}
