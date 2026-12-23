using System.Numerics;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

public class FishingTests
{
    private static readonly Vector3 Angler = new(0, 2, 0), Spot = new(6, 0, 0);

    // Water below height 0 from x 2 on, land before it.
    private static bool Water(int x, int y, int z) => y < 0 && x >= 2;
    private static bool Land(int x, int y, int z) => y < 0 && x < 2;

    // Seconds until the next bite.
    private static float UntilBite(Angling angling, bool school)
    {
        float waited = 0;
        for (; !angling.Biting && waited < 100; waited += 0.1f) angling.Update(0.1f, Angler, school);
        return waited;
    }

    [Fact]
    public void AFishIsLandedOnlyWhileItBites()
    {
        var angling = new Angling(new Random(1));
        int bites = 0;
        angling.Bitten += _ => bites++;
        Assert.Equal(Pull.Nothing, angling.PullIn());
        angling.Cast(Spot);
        Assert.Equal(Pull.TooEarly, angling.PullIn());
        Assert.Null(angling.Float);

        angling.Cast(Spot);
        Assert.InRange(UntilBite(angling, false), Angling.MinWait - 0.2f, Angling.MaxWait + 0.2f);
        Assert.Equal(Pull.Fish, angling.PullIn());

        angling.Cast(Spot);
        UntilBite(angling, false);
        for (float t = 0; t < Angling.BiteSeconds + 0.2f; t += 0.1f) angling.Update(0.1f, Angler, false);
        Assert.False(angling.Biting);
        Assert.InRange(UntilBite(angling, false), Angling.MinWait - 0.5f, Angling.MaxWait + 0.2f); // The next one comes.
        Assert.Equal(3, bites);
    }

    [Fact]
    public void FishBiteSoonerBesideASchool()
    {
        float Mean(bool school)
        {
            var angling = new Angling(new Random(2));
            return Enumerable.Range(0, 40).Average(_ =>
            {
                angling.Cast(Spot);
                return UntilBite(angling, school);
            });
        }
        Assert.InRange(Mean(false) / Mean(true), Angling.SchoolPace * 0.9f, Angling.SchoolPace * 1.1f);
    }

    [Fact]
    public void WalkingAwayBringsTheLineIn()
    {
        var angling = new Angling(new Random(3));
        angling.Cast(Spot);
        angling.Update(0.1f, Spot + new Vector3(Angling.MaxLine + 1, 0, 0), false);
        Assert.Null(angling.Float);
    }

    [Fact]
    public void TheFloatLandsOnTheSurface_NotOnLandNorTooFar()
    {
        var spot = Angling.Aim(Angler, Vector3.Normalize(new Vector3(2, -1, 0)), Water, Land);
        Assert.NotNull(spot);
        Assert.Equal(0, spot.Value.Y);
        Assert.InRange(spot.Value.X, 3.9f, 4.2f);
        Assert.Null(Angling.Aim(Angler, Vector3.Normalize(new Vector3(0.5f, -1, 0)), Water, Land));
        Assert.Null(Angling.Aim(Angler, Vector3.Normalize(new Vector3(20, -1, 0)), Water, Land));
        Assert.Null(Angling.Aim(new Vector3(5, -2, 0), Vector3.UnitX, Water, Land)); // A diver.
    }

    [Fact]
    public void AnAppleSaplingBecomesAnAppleTree_WhereSomeGrow()
    {
        using var session = new EngineSession(new GameSettings());
        Assert.True(session.BlockRegistry.TryGetBlockId("core:apple_sapling", out ushort sapling) && session.BlockRegistry.TryGetBlockId("core:tree_sapling", out ushort plain)
            && session.BlockRegistry.FruitOfSapling(plain) == null);
        string fruit = session.BlockRegistry.FruitOfSapling(sapling)!;
        var trees = TreePlacement.ToPlant(TreeSpecies.LoadAll());
        var random = new Random(4);
        foreach (var biome in new[] { Biome.Meadow, Biome.Forest, Biome.Plains })
            for (int i = 0; i < 50; i++)
                Assert.Equal(fruit, TreePlacement.ForPlanting(biome, trees, TreePlacement.RollFor(fruit, biome, trees, random)!.Value)!.Fruit);
        Assert.Null(TreePlacement.RollFor(fruit, Biome.Desert, trees, random));
    }
}
