using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Societies;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Tests;

/// <summary>A city that grows fills the gaps along its streets, then builds in front of its walls, and keeps its ways open.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class CityGrowthTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private readonly EngineSession _session;
    private readonly IReadOnlyList<Settlement> _settlements;
    private readonly SocietyRules _rules;
    private readonly SettlementBuildings _buildings;
    private readonly Queue<IJob> _jobs = new();
    private readonly PlanetAtlas _atlas;

    public CityGrowthTests(PlanetClimateTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
        _rules = SocietyRules.Load(_session.BlockRegistry)!;
        _settlements = new SocietyFounding(_atlas, _rules).Found();
        _buildings = new(new SocietyRounds(_rules, _settlements, 0, _ => true), Structures, _session.TerrainGenerator, _ => true, job => { _jobs.Enqueue(job); return true; });
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private StructurePlacement Structures => _session.TerrainGenerator.Structures!;

    /// <param name="use">The city must have a free lot for one of its buildings for this.</param>
    private (Settlement Settlement, CityPlan Plan) City(string? use = null)
    {
        var kinds = Structures.Structures.Where(s => s.Definition.City == use).ToArray();
        bool Fits(CityLot lot) => kinds.Any(s => lot.Turns % 2 == 0
            ? s.Definition.SizeX <= lot.SizeX && s.Definition.SizeZ <= lot.SizeZ
            : s.Definition.SizeX <= lot.SizeZ && s.Definition.SizeZ <= lot.SizeX);
        var places = SocietyFounding.Inhabited(_atlas);
        for (int i = 0; i < places.Count; i++)
            if (Structures.CityOf(places[i]) is { Lots.Count: > 0 } plan && (use is null || plan.Lots.Any(Fits))) return (_settlements[i], plan);
        throw new InvalidOperationException("The planet has no such city.");
    }

    private IReadOnlyList<OwnBuilding> Grow(Settlement settlement, string building, int count)
    {
        settlement.Ledger.Built[_rules.BuildingAt(building)] += count;
        _buildings.Update();
        do
        {
            while (_jobs.TryDequeue(out var job)) job.Execute(new(null!, null!, _session.BlockRegistry));
            _buildings.Update();
        } while (_jobs.Count > 0);
        return _buildings.Of(settlement.Index);
    }

    private static bool Covers(CityLot lot, StructureSite site) =>
        site.X >= lot.X && site.Z >= lot.Z && site.X + site.SizeX <= lot.X + lot.SizeX && site.Z + site.SizeZ <= lot.Z + lot.SizeZ;

    private static bool Overlap(StructureSite a, StructureSite b) => a.Meets(b.X, int.MinValue, b.Z, b.X + b.SizeX - 1, int.MaxValue, b.Z + b.SizeZ - 1);

    [Fact]
    public void ACityFillsItsLotsFirstAndThenGrowsInFrontOfTheWalls()
    {
        var (settlement, plan) = City();
        // Every street and gate as it is before anything grows.
        var ways = plan.Regions.ToDictionary(r => r.Key, r => r.Value.Path.Keys.ToHashSet());
        var built = Grow(settlement, "house", plan.Lots.Count + 12);

        var inside = built.Where(own => own.Site.Structure.Definition.City is not null).ToList();
        var outside = built.Except(inside).ToList();
        Assert.NotEmpty(inside);
        Assert.NotEmpty(outside);
        // Those on the lots came first.
        Assert.Equal(inside, built.Take(inside.Count));
        Assert.All(inside, own =>
        {
            Assert.Equal(CityUse.House, own.Site.Structure.Definition.City);
            var lot = Assert.Single(plan.Lots, lot => Covers(lot, own.Site));
            Assert.Equal((lot.Turns, lot.FloorY), (own.Site.Turns, own.Site.GroundY));
            // The street begins right in front of the door.
            var (x, z) = own.Site.Front(own.Site.Structure.Definition.SizeX / 2, 1);
            (x, z) = (WorldWrap.Block(own.Site.X + x), WorldWrap.Block(own.Site.Z + z));
            Assert.True(Structures.InRegion(StructurePlacement.Region(x), StructurePlacement.Region(z)).Path.ContainsKey((x, z)));
        });
        Assert.All(outside, own =>
        {
            Assert.True(plan.IsOutside(own.Site.X, own.Site.Z, own.Site.SizeX, own.Site.SizeZ));
            Assert.NotEmpty(own.Path);
        });
        foreach (var own in built)
        {
            var region = Structures.InRegion(StructurePlacement.Region(own.Site.X), StructurePlacement.Region(own.Site.Z));
            Assert.DoesNotContain(region.Sites, other => other != own.Site && Overlap(own.Site, other));
            for (int x = own.Site.X; x < own.Site.X + own.Site.SizeX; x++)
            for (int z = own.Site.Z; z < own.Site.Z + own.Site.SizeZ; z++)
                Assert.False(ways.TryGetValue((StructurePlacement.Region(x), StructurePlacement.Region(z)), out var way) && way.Contains((x, z)));
        }
    }

    [Theory]
    [InlineData("store", CityUse.Store)]
    [InlineData("workshop", CityUse.Workshop)]
    public void LeadersOfACityUseItsOwnBuildings(string building, string use)
    {
        // Only without a lot of its size would it stand outside.
        var (settlement, _) = City(use);
        var own = Assert.Single(Grow(settlement, building, 1));
        Assert.Equal(use, own.Site.Structure.Definition.City);
    }

    [Fact]
    public void FieldsLieInFrontOfTheWalls()
    {
        var (settlement, plan) = City();
        var built = Grow(settlement, "field", 4);
        Assert.NotEmpty(built);
        Assert.All(built, own => Assert.True(plan.IsOutside(own.Site.X, own.Site.Z, own.Site.SizeX, own.Site.SizeZ)));
    }

    [Fact]
    public void AVillageNeverBuildsAHouseOfACity()
    {
        foreach (var village in _settlements.Where(s => s.Kind == PlaceKind.Village).Take(6).ToList())
            Assert.All(Grow(village, "house", 6), own => Assert.Null(own.Site.Structure.Definition.City));
    }

    [Fact]
    public void ARegionKnowsWhereItsStreetsLie()
    {
        var (_, plan) = City();
        var (at, region) = plan.Regions.MaxBy(r => r.Value.Path.Count);
        var streets = new StructureRegion([], region.Path);
        var random = new Random(4);
        const int size = StructurePlacement.RegionSize;
        for (int i = 0; i < 400; i++)
        {
            int wide = 1 << random.Next(0, 8), x = at.X * size + random.Next(-20, size), z = at.Z * size + random.Next(-20, size);
            int y = region.Path.Values.First() + random.Next(-12, 12), high = random.Next(0, 6);
            bool expected = region.Path.Any(p => p.Key.X >= x && p.Key.X < x + wide && p.Key.Z >= z && p.Key.Z < z + wide && p.Value >= y && p.Value <= y + high);
            Assert.Equal(expected, streets.Meets(x, y, z, x + wide - 1, y + high, z + wide - 1));
        }
    }
}
