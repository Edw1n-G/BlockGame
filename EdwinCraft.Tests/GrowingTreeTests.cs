using System.Numerics;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Core.Vegetation.Growth;

namespace EdwinCraft.Tests;

public class GrowingTreeTests
{
    private const int Full = 45;

    // Rules of its own, so that tuning the shipped species does not move these tests.
    private static TreeSpecies Species(string growth = "{}", float height = 20) => TreeSpecies.Parse("test",
        $$"""{ "height": {{height}}, "sizeVariation": 0, "trunkRadius": 0.4, "leafSize": 1, "growMinutes": 45, "fruit": "core:apple", "fruitPerHundredLeaves": 5, "growth": {{growth}} }""");

    private static TreeBranch ThickestBranch(GrowingTree tree) =>
        tree.Skeleton().Branches.Where(b => b.Level == 1 && !b.Dead).MaxBy(b => b.Radii[0])!;

    [Fact]
    public void GrowsFromASeedlingToATreeWithALeafyCrown()
    {
        var tree = new GrowingTree(Species(), 7);
        tree.GrowTo(2);
        Assert.InRange(tree.Height, 0.3f, 5);
        float height = tree.Height, radius = tree.TrunkRadius;
        foreach (int season in new[] { 10, 20, Full })
        {
            tree.GrowTo(season);
            Assert.True(tree.TrunkRadius > radius, $"The trunk did not thicken until season {season}");
            Assert.True(tree.Height > height, $"The tree did not get taller until season {season}");
            (height, radius) = (tree.Height, tree.TrunkRadius);
        }
        Assert.InRange(height, 15, 20.5f);
        Assert.InRange(radius, 0.3f, 1.2f);
        var shape = tree.Skeleton();
        Assert.True(shape.Leaves.Count > 200, $"Only {shape.Leaves.Count} leaf clusters");
        Assert.NotEmpty(shape.Fruits);
        Assert.True(shape.Branches.Count(b => b.Level == 2) > 50, "Branches should fork again and again");
    }

    [Fact]
    public void AnOldTreeKeepsItsCrownAndGetsThicker()
    {
        var tree = GrowingTree.After(Species(), 7, Full);
        int leaves = tree.Skeleton().Leaves.Count;
        float radius = tree.TrunkRadius;
        tree.GrowTo(Full * 4);
        Assert.True(tree.Skeleton().Leaves.Count > leaves / 2, $"{tree.Skeleton().Leaves.Count} of {leaves} leaf clusters are left");
        Assert.True(tree.TrunkRadius > radius * 1.2f);
        Assert.InRange(tree.ShootCount, 1, GrowingTree.MaxShoots);
    }

    [Fact]
    public void TheSameHistoryGivesTheSameTree()
    {
        var branch = ThickestBranch(GrowingTree.After(Species(), 7, 20)).Key;
        GrowthEvent[] cuts = [new(20, branch), new(30, 0, 1)];
        Assert.Equal(GrowingTree.After(Species(), 7, 40, cuts).Fingerprint(), GrowingTree.After(Species(), 7, 40, cuts).Fingerprint());

        // Looking at the tree in between changes nothing.
        var watched = new GrowingTree(Species(), 7);
        for (int season = 1; season <= 40; season++)
        {
            watched.GrowTo(season);
            watched.Skeleton();
            foreach (var cut in cuts) if (cut.Season == season) Assert.True(watched.Apply(cut));
        }
        Assert.Equal(GrowingTree.After(Species(), 7, 40, cuts).Fingerprint(), watched.Fingerprint());
        Assert.NotEqual(GrowingTree.After(Species(), 8, 40).Fingerprint(), GrowingTree.After(Species(), 7, 40).Fingerprint());
    }

    /// <summary>
    /// Players see the same trees only if every machine works out the same bits, so this number has to hold on Windows
    /// and Linux alike. Changing the growth on purpose changes it: put the new one here.
    /// </summary>
    [Fact]
    public void EveryMachineGrowsTheSameTree() =>
        Assert.Equal(6856534601550554731UL, GrowingTree.After(Species(), 7, Full, [new(20, 0, 1)], 0.5f).Fingerprint());

    [Fact]
    public void ACutBranchIsGoneAndNewOnesFillTheGap()
    {
        var tree = GrowingTree.After(Species(), 7, Full);
        var before = tree.Skeleton();
        var branch = ThickestBranch(tree);
        Assert.True(tree.Apply(new GrowthEvent(Full, branch.Key)));
        Assert.False(tree.Apply(new GrowthEvent(Full, branch.Key)), "It cannot be cut twice");
        var after = tree.Skeleton();
        Assert.DoesNotContain(after.Branches, b => b.Key == branch.Key);
        Assert.True(after.Leaves.Count < before.Leaves.Count);

        var root = branch.Points[0];
        var old = after.Branches.Select(b => b.Key).ToHashSet();
        tree.GrowTo(Full + 6);
        Assert.Contains(tree.Skeleton().Branches, b => !old.Contains(b.Key) && Vector3.Distance(b.Points[0], root) < 3);
        Assert.DoesNotContain(tree.Skeleton().Branches, b => b.Key == branch.Key);
    }

    [Fact]
    public void AStumpSendsUpSeveralNewStems()
    {
        var tree = GrowingTree.After(Species(), 7, Full);
        Assert.True(tree.Apply(new GrowthEvent(Full, 0, 0.9f)));
        var stump = tree.Skeleton();
        Assert.Single(stump.Branches);
        Assert.Empty(stump.Leaves);
        Assert.InRange(stump.Height, 0.8f, 1);

        tree.GrowTo(Full * 2);
        var grown = tree.Skeleton();
        Assert.InRange(grown.Height, 12, 20.5f);
        Assert.InRange(grown.Branches.Count(b => b.Level == 0), 3, 4);
        Assert.True(grown.Leaves.Count > 200);
    }

    [Fact]
    public void AStumpOfASpeciesWithoutStemsStaysDead()
    {
        var tree = GrowingTree.After(Species("""{ "stumpStems": 0 }"""), 7, 60, [new(30, 0, 1)]);
        Assert.Empty(tree.Skeleton().Leaves);
        Assert.True(tree.Skeleton().Branches.Count <= 1);
    }

    [Fact]
    public void ATreeInADenseWoodIsBareBelowItsCrown()
    {
        static float LowestLeaf(float crowding) => GrowingTree.After(Species(), 7, 60, crowding: crowding).Skeleton().Leaves.Min(l => l.Center.Y);
        Assert.True(LowestLeaf(1) > LowestLeaf(0) + 2, $"Lowest leaves at {LowestLeaf(1)} in the wood and {LowestLeaf(0)} in the open");
    }

    [Fact]
    public void ShadedBranchesDieAndStayBareForAWhile()
    {
        var tree = new GrowingTree(Species(), 7);
        var dead = new HashSet<uint>();
        for (int season = 1; season <= 25; season++)
        {
            tree.GrowTo(season);
            var shape = tree.Skeleton();
            for (int b = 0; b < shape.Branches.Count; b++)
            {
                if (!shape.Branches[b].Dead) continue;
                dead.Add(shape.Branches[b].Key);
                Assert.DoesNotContain(shape.Leaves, l => l.Branch == b);
            }
        }
        Assert.NotEmpty(dead);
        Assert.True(dead.Count > tree.Skeleton().Branches.Count(b => b.Dead), "Some of it should have fallen by now");
    }

    [Fact]
    public void AGiantHasATrunkSeveralBlocksThick()
    {
        var giant = GrowingTree.After(Species("""{ "shootLength": 0.85, "supply": 560, "ringArea": 5e-4, "clearTrunk": 0.3, "leafSize": 1.7 }""", 46), 7, 80);
        Assert.InRange(giant.Height, 35, 46.5f);
        Assert.InRange(giant.TrunkRadius * 2, 2.5f, 6);
    }

    [Fact]
    public void BranchesComeInPreorder()
    {
        var shape = GrowingTree.After(Species(), 7, 30, [new(20, 0, 1)]).Skeleton();
        Assert.Equal(-1, shape.Branches[0].Parent);
        Assert.Equal(shape.Branches.Count - 1, shape.Branches[0].LastDescendant);
        for (int i = 1; i < shape.Branches.Count; i++)
        {
            Assert.InRange(shape.Branches[i].Parent, 0, i - 1);
            Assert.True(shape.Branches[shape.Branches[i].Parent].LastDescendant >= shape.Branches[i].LastDescendant);
        }
        Assert.Equal(shape.Branches.Count, shape.Branches.Select(b => b.Key).Distinct().Count());
        Assert.All(shape.Leaves, l => Assert.InRange(l.Branch, 0, shape.Branches.Count - 1));
    }

    [Theory]
    [InlineData("""{ "seasons": 0, "shootLength": 0, "buds": 99, "orders": 99, "shootsPerSeason": 99, "supply": 1e9, "vigour": 1e9, "shedding": 0, "shade": 0 }""")]
    [InlineData("""{ "wobble": 1000, "upturn": -50, "reach": 100, "ringArea": 100, "waking": 5 }""")]
    public void NoFileCanMakeATreeGrowWithoutEnd(string growth)
    {
        var tree = GrowingTree.After(Species(growth), 7, 60);
        Assert.InRange(tree.ShootCount, 1, GrowingTree.MaxShoots);
        Assert.All(tree.Skeleton().Branches.SelectMany(b => b.Points), p => Assert.True(float.IsFinite(p.X + p.Y + p.Z)));
    }

    [Fact]
    public void ASpeciesWithoutGrowthRulesCannotGrowSeasonBySeason()
    {
        var fixedForm = TreeSpecies.Parse("fixed", """{ "height": 10, "trunkRadius": 0.2, "leafSize": 1, "growMinutes": 10 }""");
        Assert.Null(fixedForm.Growth);
        Assert.Throws<ArgumentException>(() => new GrowingTree(fixedForm, 1));
    }

    [Fact]
    public void ShippedSpeciesWithGrowthRulesHaveACrownWhenGrownAndOld()
    {
        var species = TreeSpecies.LoadAll().Where(s => s.Growth != null).ToList();
        Assert.NotEmpty(species);
        foreach (var s in species)
        foreach (uint seed in new uint[] { 1, 2, 3 })
        foreach (float age in new[] { 1, 2f })
        {
            var tree = GrowingTree.After(s, seed, (int)(s.Growth!.Seasons * age));
            Assert.True(tree.Skeleton().Leaves.Count > 40, $"{s.Name} {seed} at {age}: {tree.Skeleton().Leaves.Count} leaf clusters");
            Assert.True(tree.Height > s.Height * 0.65f, $"{s.Name} {seed} at {age}: {tree.Height} high");
        }
    }

    [Fact]
    public void SteadySineAndCosineMatchTheRealOnes()
    {
        for (int i = -400; i <= 400; i++)
        {
            double turns = i / 123.0;
            var (sin, cos) = SteadyMath.SinCosTurns(turns);
            Assert.Equal(Math.Sin(turns * 2 * Math.PI), sin, 5);
            Assert.Equal(Math.Cos(turns * 2 * Math.PI), cos, 5);
        }
    }
}
