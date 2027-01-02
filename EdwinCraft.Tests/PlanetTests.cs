using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Tests;

/// <summary>Planets on a coarse grid (64 blocks per point), which take a fraction of the time and follow the same rules.</summary>
public sealed class PlanetTests(PlanetTests.Planets planets) : IClassFixture<PlanetTests.Planets>, IDisposable
{
    private const int Size = 256;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("planet-");

    public sealed class Planets
    {
        public readonly Dictionary<int, PlanetAtlas> BySeed = new() { [1] = new PlanetBuilder(1, Size).Build(), [7] = new PlanetBuilder(7, Size).Build() };
    }

    private static IEnumerable<int> Points(PlanetAtlas atlas) => Enumerable.Range(0, atlas.Grid.Count);

    [Theory, InlineData(1), InlineData(7)]
    public void AnOceanRemains_AndThereAreHighMountains(int seed)
    {
        var atlas = planets.BySeed[seed];
        // With the part of it that stands higher in the middle lands.
        Assert.InRange(Points(atlas).Count(atlas.IsEnd) / (float)atlas.Grid.Count, 0.1f, 0.26f);
        Assert.Contains(Points(atlas), atlas.IsSea);
        // The full grid resolves the peaks, which end 60 to 150 blocks higher, above PlanetAtlas.CloudHeight.
        Assert.InRange(Points(atlas).Max(atlas.HeightAt), 200, 560);
        // The bottom of a higher sea may lie below the ocean.
        Assert.All(Points(atlas), p => Assert.True(atlas.HeightAt(p) < 0 ? atlas.IsSea(p) || atlas.IsLake(p) : !atlas.IsSea(p)));
    }

    // 10 has an ocean with straits, the others only one basin.
    [Theory, InlineData(1), InlineData(7), InlineData(10)]
    public void HigherSeasStandAtHeightsOfTheirOwn_AndRunOver(int seed)
    {
        var atlas = planets.BySeed.TryGetValue(seed, out var known) ? known : new PlanetBuilder(seed, Size).Build();
        var high = Points(atlas).Where(p => atlas.IsBroad(p) && !atlas.IsSea(p)).ToArray();
        Assert.True(high.Select(p => MathF.Round(atlas.LevelAt(p) / 6)).Distinct().Count() >= 3);
        Assert.InRange(high.Union(Points(atlas).Where(atlas.IsEnd)).Count() / (float)atlas.Grid.Count, 0.15f, 0.33f);
        Assert.All(high, p =>
        {
            Assert.InRange(atlas.LevelAt(p), 1, 90 + PlanetAtlas.MiddleLift);
            int at = p;
            while (atlas.IsLake(at) && !atlas.IsEnd(at)) at = atlas.Downstream(at);
            // A rim may stand in between.
            Assert.True(atlas.IsEnd(at) || atlas.IsLifted(at) != atlas.IsLifted(p) || atlas.LevelAt(at) <= atlas.LevelAt(p) + 0.1f);
        });
    }

    // 23, 27, 32 and 37 once had a third of their land as desert; each of the seeds had several seas.
    [Theory, InlineData(1), InlineData(3), InlineData(23), InlineData(27), InlineData(32), InlineData(37)]
    public void OneOceanCoversAQuarter(int seed)
    {
        var grid = new PlanetGrid(512, PlanetBuilder.DefaultPeriod);
        var above = new Landform(seed).AboveCoast(grid);
        int sea = above.Count(h => h < 0);
        Assert.InRange(sea / (float)grid.Count, 0.23f, 0.27f);
        // From any point of it one can sail to all others.
        var seen = new bool[grid.Count];
        var open = new Queue<int>([Array.FindIndex(above, h => h < 0)]);
        seen[open.Peek()] = true;
        int reached = 0;
        while (open.TryDequeue(out int point))
        {
            reached++;
            for (int d = 0; d < 8; d++)
                if (grid.Next(point, d) is var next && above[next] < 0 && !seen[next]) { seen[next] = true; open.Enqueue(next); }
        }
        Assert.Equal(sea, reached);
    }

    [Theory, InlineData(23), InlineData(27), InlineData(32), InlineData(37)]
    public void DesertsStaySmall_TownsAreJoined_AndNobodyStartsInASwamp(int seed)
    {
        var atlas = new PlanetBuilder(seed, Size).Build();
        var land = Points(atlas).Where(p => !atlas.IsSea(p)).ToArray();
        Assert.InRange(land.Count(p => atlas.TemperatureAt(p) > Climate.DesertWarmth && atlas.RainAt(p) < Climate.DesertRain) / (float)land.Length, 0.05f, Climate.MostDesert + 0.02f);

        Assert.True(atlas.MoistureAt(atlas.Start!.Value) < PlanetClimate.SwampMoisture);

        // Every city and town can be reached by road from the first, unless water, a rim or more than 6,000 blocks lie between.
        var beside = atlas.Roads.SelectMany(r => r.Points.Zip(r.Points.Skip(1))).SelectMany(p => new[] { p, (p.Second, p.First) }).ToLookup(p => p.Item1, p => p.Item2);
        var towns = atlas.Places.Where(p => p.Kind is PlaceKind.City or PlaceKind.Town).Select(p => p.Point).ToArray();
        int Reached(int start, Func<int, IEnumerable<int>> next)
        {
            var seen = new HashSet<int> { start };
            var open = new Queue<int>(seen);
            while (open.TryDequeue(out int point)) foreach (int n in next(point)) if (seen.Add(n)) open.Enqueue(n);
            return towns.Count(seen.Contains);
        }
        int byRoad = towns.Max(t => Reached(t, p => beside[p]));
        int onFoot = towns.Max(t => Reached(t, p => Enumerable.Range(0, 8).Select(d => atlas.Grid.Next(p, d)).Where(n => !atlas.IsSea(n) && !atlas.IsLake(n) && !IsClosed(n))));
        Assert.Equal(onFoot, byRoad);

        bool IsClosed(int p) => atlas.Grid.Block(p) is var (x, z) && (atlas.StartRim?.Closes(x, z) == true || atlas.FarRim?.Closes(x, z) == true);
    }

    [Theory, InlineData(1), InlineData(7)]
    public void EveryRiverAndLakeRunsDownToTheSea(int seed)
    {
        var atlas = planets.BySeed[seed];
        var water = Points(atlas).Where(p => atlas.IsLake(p) || atlas.IsRiver(p)).ToArray();
        Assert.NotEmpty(water);
        Assert.Contains(water, atlas.IsLake);
        foreach (int from in water)
        {
            int at = from, steps = 0;
            for (; !atlas.IsEnd(at); at = atlas.Downstream(at)) Assert.True(steps++ < atlas.Grid.Count, "the water runs in a circle");
        }
    }

    [Theory, InlineData(1), InlineData(7)]
    public void WaterMovesTheWayItRuns(int seed)
    {
        var atlas = planets.BySeed[seed];
        var water = Points(atlas).Where(p => !atlas.IsEnd(p) && (atlas.IsLake(p) || atlas.IsRiver(p))).ToArray();
        Assert.All(water, p => Assert.InRange(atlas.Flow(p).Length(), 0, 3.001f));
        int along = water.Count(p =>
        {
            var (x, z) = atlas.Grid.Way(p, atlas.Downstream(p));
            return System.Numerics.Vector2.Dot(atlas.Flow(p), new(x, z)) > 0;
        });
        Assert.True(along > 0.9 * water.Length, $"{along} of {water.Length}");
        Assert.All(Points(atlas).Where(atlas.IsEnd), p => Assert.Equal(default, atlas.Flow(p)));
    }

    [Theory, InlineData(1), InlineData(7)]
    public void ItIsWarmInTheMiddle_ColdAtTheBorder_AndWetterBesideRivers(int seed)
    {
        var atlas = planets.BySeed[seed];
        var grid = atlas.Grid;
        float Mean(int row) => Enumerable.Range(0, Size).Average(column => atlas.TemperatureAt(grid.At(column, row)));
        Assert.True(Mean(Size / 2) > 18);
        Assert.True(Mean(0) < -5);
        Assert.All(Points(atlas), p => Assert.True(atlas.MoistureAt(p) >= atlas.RainAt(p) - 0.03f));
        var rivers = Points(atlas).Where(atlas.IsRiver).ToArray();
        Assert.True(rivers.Average(atlas.MoistureAt) > rivers.Average(atlas.RainAt) + 0.5f);
        var land = Points(atlas).Where(p => !atlas.IsSea(p)).ToArray();
        Assert.True(land.Count(p => atlas.TemperatureAt(p) > Climate.DesertWarmth && atlas.RainAt(p) < Climate.DesertRain) <= (Climate.MostDesert + 0.02f) * land.Length);
    }

    [Theory, InlineData(1), InlineData(7)]
    public void EveryPlanetHasPeopleGiantForestsAndIslands(int seed)
    {
        var atlas = planets.BySeed[seed];
        int Count(PlaceKind kind) => atlas.Places.Count(p => p.Kind == kind);
        Assert.Equal(Wonders.GiantForests, Count(PlaceKind.GiantForest));
        Assert.All(new[] { PlaceKind.City, PlaceKind.Town, PlaceKind.Village, PlaceKind.Outpost, PlaceKind.FloatingIslands }, kind => Assert.True(Count(kind) > 0, kind.ToString()));
        Assert.All(atlas.Places, p => Assert.False(atlas.IsSea(p.Point)));
        Assert.All(atlas.Places.Where(p => p.Kind == PlaceKind.GiantForest), p =>
        {
            Assert.True(atlas.MagicAt(p.Point) > 0.99f);
            Assert.True(atlas.RainAt(p.Point) >= Wonders.ForestRain - 0.02f);
        });
        Assert.Contains(atlas.Places, p => p.Kind == PlaceKind.Village && p.Point == atlas.Start);
    }

    [Theory, InlineData(1), InlineData(7)]
    public void RoadsStayOnLand_AndEveryOutpostHasATrail(int seed)
    {
        var atlas = planets.BySeed[seed];
        Assert.Contains(atlas.Roads, road => !road.Trail);
        foreach (var road in atlas.Roads)
        {
            Assert.All(road.Points, p => Assert.False(atlas.IsSea(p)));
            Assert.All(road.Points.Zip(road.Points.Skip(1)), step => Assert.True(atlas.Grid.Distance(step.First, step.Second) < 1.5f * atlas.Grid.Spacing));
        }
        foreach (var post in atlas.Places.Where(p => p.Kind == PlaceKind.Outpost))
            Assert.Contains(atlas.Roads, road => road.Trail && road.Points[0] == post.Point);
    }

    [Fact]
    public void ThePlanetHasNoSeam()
    {
        var atlas = planets.BySeed[7];
        for (int z = -8000; z < 8000; z += 487)
            Assert.Equal(atlas.Height(-8192, z), atlas.Height(8192, z), 3);
        for (int x = -8000; x < 8000; x += 487)
            Assert.Equal(atlas.Temperature(x, -8192), atlas.Temperature(x, 8192), 3);
    }

    [Fact]
    public void TheSameSeedMakesTheSamePlanet_AlsoFromTheFile()
    {
        byte[] first = [], second = [];
        new PlanetBuilder(7, Size).Build(file: contents => first = contents);
        new PlanetBuilder(7, Size).Build(file: contents => second = contents);
        Assert.Equal(first, second);
        var read = PlanetFile.Read(new MemoryStream(first), 7, Size, PlanetBuilder.DefaultPeriod)!;
        var built = planets.BySeed[7];
        Assert.All(Points(built), p => Assert.Equal((built.HeightAt(p), built.LevelAt(p), built.MoistureAt(p), built.Discharge(p), built.Downstream(p)),
            (read.HeightAt(p), read.LevelAt(p), read.MoistureAt(p), read.Discharge(p), read.Downstream(p))));
        Assert.Equal(built.Places, read.Places);
        Assert.Equal(built.Start, read.Start);
        Assert.Equal(built.StartRim!.Radii, read.StartRim!.Radii);
        Assert.Equal(built.FarRim!.Radii, read.FarRim!.Radii);
        Assert.Equal(built.FarRim.Gates, read.FarRim.Gates);
    }

    [Fact]
    public void AFileOfAnotherWorldOrABrokenOneIsNotUsed()
    {
        byte[] file = [];
        new PlanetBuilder(3, 64).Build(file: contents => file = contents);
        Assert.Null(PlanetFile.Read(new MemoryStream(file), 4, 64, PlanetBuilder.DefaultPeriod));
        Assert.ThrowsAny<Exception>(() => PlanetFile.Read(new MemoryStream(file[..(file.Length / 2)]), 3, 64, PlanetBuilder.DefaultPeriod));

        var store = new PlanetStore(_folder.FullName, new GameSettings { Seed = 3 }, 64);
        Assert.False(store.Exists);
        File.WriteAllBytes(Path.Combine(_folder.FullName, PlanetFile.FileName), file[..(file.Length / 2)]);
        Assert.Null(store.TryLoad());
        File.WriteAllBytes(Path.Combine(_folder.FullName, PlanetFile.FileName), [1, 2]);
        Assert.False(store.Exists);
        Assert.Null(store.TryLoad());
    }

    [Fact]
    public void ANewWorldGetsItsPlanetOnce_AndKeepsIt()
    {
        var settings = new GameSettings { Seed = 5, SaveDirectory = _folder.FullName };
        Assert.Null(PlanetStore.For(settings)); // Off by default.
        settings.PlanetMap = true;
        Assert.NotNull(PlanetStore.For(settings));
        settings.SetMapSize(256);
        Assert.Null(PlanetStore.For(settings));
        settings.SetMapSize(PlanetStore.MapSize);

        string world = ChunkStore.WorldDirectory(_folder.FullName, settings.Seed, settings.Worldtype);
        var store = new PlanetStore(world, settings, 64);
        var progress = new List<PlanetProgress>();
        store.Make(progress.Add, CancellationToken.None);
        Assert.True(store.Exists);
        Assert.NotNull(store.TryLoad());
        Assert.Equal(progress.OrderBy(p => p.Done), progress);
        Assert.Equal(1, progress[^1].Done);
        Assert.NotNull(progress[^1].Picture);
        // The world remembers its planet, whatever the menu says later.
        settings.PlanetMap = false;
        Assert.NotNull(PlanetStore.For(settings));
        Assert.True(WorldManifest.TryLoad(world)!.PlanetMap);
    }

    [Fact]
    public void TheCalculationCanBeStopped()
    {
        using var cancel = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => new PlanetBuilder(2, Size).Build(progress =>
        {
            if (progress.Done > 0.05f) cancel.Cancel();
        }, cancel: cancel.Token));
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
