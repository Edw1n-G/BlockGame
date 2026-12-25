using EdwinCraft.Core.Vegetation;
using EdwinCraft.Core.Vegetation.Growth;

namespace EdwinCraft.Tests;

public class TreeLifeTests
{
    private const int Full = 45;
    private const double Season = 60; // 45 minutes for 45 seasons.

    private static TreeSpecies Species(string growth = "{}") => TreeSpecies.Parse("test",
        $$"""{ "height": 20, "sizeVariation": 0, "trunkRadius": 0.4, "leafSize": 1, "growMinutes": 45, "growth": {{growth}} }""");

    private static GeneratedPlant Plant(uint seed, float maturity = 0, string growth = "{}") => new(3, 10, 5, Species(growth), seed, maturity);
    private static TreeChange Cut(double time, uint key = 0, float height = 1) => new(TreeChangeKind.Cut, 3, 10, 5, key, height, time);
    private static TreeChange Roof(double time, float height) => new(TreeChangeKind.Roof, 3, 10, 5, 0, height, time);

    [Fact]
    public void APlantedTreeAgesWithTheClockOfTheWorld()
    {
        var life = TreeLife.Planted(Plant(7), 1000);
        Assert.Equal(1, life.At(0).Season);
        Assert.Equal(1, life.At(1000 + Season / 2).Season);
        Assert.Equal(11, life.At(1000 + 10.5 * Season).Season);
        // Nobody was here in between: the tree is the one that was watched all the time.
        Assert.Equal(GrowingTree.After(life.Species, 7, 11).Fingerprint(), life.At(1000 + 10.5 * Season).Grow().Fingerprint());
    }

    [Fact]
    public void AnOldTreeDiesStandsBareAndANewOneFollows()
    {
        var life = TreeLife.Planted(Plant(7), 0);
        Assert.InRange(life.LifeSeasons, Full * 3, Full * 5);
        var last = life.At((life.LifeSeasons - 0.5) * Season);
        Assert.False(last.Dead);
        var bare = life.At((life.LifeSeasons + 4.5) * Season);
        Assert.Equal((0L, true), (bare.Generation, bare.Dead));
        var shape = bare.Grow().Skeleton();
        Assert.NotEmpty(shape.Branches);
        Assert.Empty(shape.Leaves);
        Assert.All(shape.Branches, b => Assert.True(b.Dead));

        var next = life.At((life.LifeSeasons + Species().Growth!.SnagSeasons + 20.5) * Season);
        Assert.Equal((1L, false, 21), (next.Generation, next.Dead, next.Season));
        Assert.NotEqual(life.Seed, next.Seed);
        Assert.NotEmpty(next.Grow().Skeleton().Leaves);
        // Far in the future it is still quick to say which tree stands there.
        Assert.InRange(life.At(1e15).Season, 1, Full * 5 + 12);
    }

    [Fact]
    public void ASpeciesCanLiveForever()
    {
        var life = TreeLife.Planted(Plant(7, growth: """{ "lifespan": 0 }"""), 0);
        var old = life.At(1e12);
        Assert.Equal((0L, false, Full * 4), (old.Generation, old.Dead, old.Season));
        // It still grows back what was cut from it.
        TreeChange[] felled = [Cut(1e12)];
        Assert.True(life.At(1e12, felled).Grow().Height < 1.5f);
        Assert.True(life.At(1e12 + Season * 20, felled).Grow().Height > 5);
        Assert.Equal(Full * 5, life.At(2e12, felled).Season);
    }

    [Fact]
    public void CutsHappenAtTheirTimeAndEndWithTheirTree()
    {
        var life = TreeLife.Planted(Plant(7), 0);
        TreeChange[] felled = [Cut(30.5 * Season, height: 1)];
        Assert.Equal(GrowingTree.After(life.Species, 7, 41, [new GrowthEvent(31, 0, 1)]).Fingerprint(), life.At(40.5 * Season, felled).Grow().Fingerprint());
        // A clock that is a little behind shows the cut all the same.
        Assert.True(life.At(30.4 * Season, felled).Grow().Height < 1.5f);
        double later = (life.LifeSeasons + 30.5) * Season;
        Assert.Empty(life.At(later, felled).Events);
        Assert.Equal(life.At(later).Grow().Fingerprint(), life.At(later, felled).Grow().Fingerprint());
    }

    [Fact]
    public void ADeadTreeDoesNotSproutFromItsStump()
    {
        var life = TreeLife.Planted(Plant(7), 0);
        var stump = life.At((life.LifeSeasons + 8.5) * Season, [Cut((life.LifeSeasons + 2.5) * Season)]).Grow();
        Assert.Empty(stump.Skeleton().Leaves);
        Assert.Equal(0, stump.Height);
        Assert.NotEqual(0, stump.ShootCount);
    }

    [Fact]
    public void ARoofKeepsATreeLowUntilItIsGone_AndTheNextTreeToo()
    {
        var life = TreeLife.Planted(Plant(7), 0);
        TreeChange[] roof = [Roof(0, 6)];
        Assert.InRange(life.At(45.5 * Season, roof).Grow().Height, 3, 6);
        Assert.True(life.At(60.5 * Season, [.. roof, Roof(45 * Season, 0)]).Grow().Height > 7);
        double next = (life.LifeSeasons + 12 + 40.5) * Season;
        Assert.Equal(1, life.At(next, roof).Generation);
        Assert.InRange(life.At(next, roof).Grow().Height, 3, 6);
        Assert.True(life.At(next, [.. roof, Roof(45 * Season, 0)]).Grow().Height > 10);
    }

    [Fact]
    public void AWoodIsOfAllAgesAndDiesTreeByTree()
    {
        var wood = Enumerable.Range(1, 400).Select(i => TreeLife.Wild(Plant((uint)i * 7919, 1.2f))).ToList();
        for (int seasons = 0; seasons <= Full * 6; seasons += Full)
        {
            var now = wood.Select(t => t.At(seasons * Season)).ToList();
            Assert.InRange(now.Count(t => t.Dead), 1, 80);
            Assert.True(now.Count(t => t.Season > Full * 0.6f && !t.Dead) > 200, $"After {seasons} seasons the wood is young");
        }
        // A young one starts as old as its maturity says.
        Assert.InRange(TreeLife.Wild(Plant(7, 0.5f)).At(0).Season, 22, 24);
    }

    [Fact]
    public void AHistoryKeepsChangesInOrderAndOnlyThoseThatChangeSomething()
    {
        var history = new TreeHistory();
        Assert.NotNull(history.Apply(Cut(100, 8)));
        Assert.Null(history.Apply(Cut(102, 8))); // Two players cut the same branch.
        Assert.NotNull(history.Apply(Cut(200, 8))); // The next tree can have a branch of that name.
        Assert.Equal(200, history.Apply(Cut(150, 9))!.Value.Time); // The world's clock went back.
        Assert.NotNull(history.Apply(Cut(200, 0, 3)));
        Assert.Null(history.Apply(Cut(201, 0, 4)));
        Assert.NotNull(history.Apply(Cut(201, 0, 1)));
        Assert.NotNull(history.Apply(Roof(300, 6)));
        Assert.Null(history.Apply(Roof(400, 6)));
        Assert.Null(history.Apply(Cut(double.NaN)));
        Assert.Null(history.Apply(Cut(500, 1) with { Kind = (TreeChangeKind)9 }));
        Assert.Equal(6, history.Count);
        Assert.Equal(6, history.ChangesAt(3, 10, 5).Count);
        Assert.Empty(history.ChangesAt(4, 10, 5));
    }

    [Fact]
    public void PlantingAndDiggingOutStartAnew()
    {
        var history = new TreeHistory();
        GeneratedPlant? Planted(int x, int y, int z, uint roll) => new GeneratedPlant(x, y, z, Species(), roll, 0);
        var wild = Plant(5, 0.5f);
        Assert.Null(history.LifeAt(3, 10, 5, null, Planted));
        Assert.Equal(5u, history.LifeAt(3, 10, 5, wild, Planted)!.Seed);
        history.Apply(Cut(10, 8));
        history.Apply(new TreeChange(TreeChangeKind.Remove, 3, 10, 5, Time: 20));
        Assert.Null(history.LifeAt(3, 10, 5, wild, Planted));
        Assert.Null(history.Apply(Cut(30, 8)));
        Assert.Equal(1, history.Count);
        history.Apply(new TreeChange(TreeChangeKind.Plant, 3, 10, 5, 77, Time: 40));
        var life = history.LifeAt(3, 10, 5, wild, Planted)!;
        Assert.Equal((77u, 40.0), (life.Seed, life.Born));
        Assert.Equal(1, history.Count);
        // The planting outlasts any number of cuts.
        for (uint key = 1; key < 200; key++) history.Apply(Cut(50 + key, key));
        Assert.Equal(TreeHistory.MaxPerTree, history.Count);
        Assert.Equal(TreeChangeKind.Plant, history.ChangesAt(3, 10, 5)[0].Kind);
    }

    [Fact]
    public void AHistoryComesBackFromTheDiskAndABrokenFileIsReported()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"trees-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, TreeHistoryStore.FileName);
            Assert.Equal(0, TreeHistoryStore.Load(path).Count);
            var history = new TreeHistory();
            history.Apply(new TreeChange(TreeChangeKind.Plant, -3, 10, 5, 77, Time: 40.25));
            history.Apply(new TreeChange(TreeChangeKind.Cut, -3, 10, 5, 8, 0, 90));
            history.Apply(new TreeChange(TreeChangeKind.Remove, 9, 200, -5, Time: 91));
            TreeHistoryStore.Save(history, path);
            Assert.Equal(history.Changes, TreeHistoryStore.Load(path).Changes);
            File.WriteAllBytes(path, File.ReadAllBytes(path)[..30]);
            Assert.Throws<InvalidDataException>(() => TreeHistoryStore.Load(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}
