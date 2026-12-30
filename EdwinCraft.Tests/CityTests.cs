using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Tests;

/// <summary>The cities of a planet as a whole, on a coarse map, and the files of their buildings.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class CityTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private static readonly string[] Uses =
    [
        CityUse.House, CityUse.Workshop, CityUse.Inn, CityUse.Store, CityUse.Hall, CityUse.Temple, CityUse.Keep, CityUse.Fountain, CityUse.Stall,
        CityUse.Lamp, CityUse.Wall, CityUse.Tower, CityUse.Gate, CityUse.Pier, CityUse.Boat
    ];

    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private TerrainGenerator Generator => _session.TerrainGenerator;

    public CityTests(PlanetClimateTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = NewSession();
    }

    private EngineSession NewSession() => new(new EngineContext(NullChunkGpuMeshFactory.Instance,
        settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private static int Region(int block) => (int)Math.Floor(block / (double)StructurePlacement.RegionSize);

    private (PlanetPlace Place, CityPlan Plan)[] Cities()
    {
        var cities = _atlas.Places.Where(p => p.Kind == PlaceKind.City).Select(p => (p, Generator.Structures!.CityOf(p)!)).Where(c => c.Item2 is not null).ToArray();
        Assert.NotEmpty(cities);
        return cities;
    }

    private static int Count(CityPlan plan, string use) => plan.Sites.Count(s => s.Structure.Definition.City == use);

    [Fact]
    public void EveryClimateHasEveryBuildingOfACity()
    {
        foreach (var biome in Enum.GetValues<Biome>())
            foreach (string use in Uses)
            {
                var names = StructureDefinition.Shipped.Where(d => d.City == use && d.Biomes.Contains(biome)).Select(d => d.Name).ToArray();
                Assert.NotEmpty(names);
                // One look per climate: no roofs of another one between them.
                Assert.Single(names.Select(n => n.Contains('@') ? n[n.IndexOf('@')..] : "").Distinct());
            }
    }

    [Fact]
    public void ACityHasAMarketAndLandmarksAndAWallWithGates()
    {
        var cities = Cities();
        Assert.True(cities.Length > 0.7 * _atlas.Places.Count(p => p.Kind == PlaceKind.City));
        foreach (var (place, plan) in cities)
        {
            string name = $"city at {_atlas.Grid.Block(place.Point)}";
            Assert.True(Count(plan, CityUse.Hall) == 1 && Count(plan, CityUse.Temple) == 1 && Count(plan, CityUse.Fountain) == 1, name);
            Assert.True(Count(plan, CityUse.Stall) >= 2 && Count(plan, CityUse.Gate) >= 1 && Count(plan, CityUse.Tower) >= 3 && Count(plan, CityUse.Wall) >= 8, name);
            Assert.InRange(plan.Sites.Count(s => s.Structure.Definition.Inhabited), 15, 80);
            Assert.NotEmpty(plan.Lots);
            var market = plan.Market;
            var fountain = plan.Sites.Single(s => s.Structure.Definition.City == CityUse.Fountain);
            Assert.InRange(WorldWrap.Block(fountain.X - market.X), 0, market.SizeX);
            Assert.InRange(WorldWrap.Block(fountain.Z - market.Z), 0, market.SizeZ);
        }
    }

    [Fact]
    public void BuildingsStayInTheirRegion_ApartFromEachOther_AndOnTheirGround()
    {
        foreach (var (_, plan) in Cities())
            foreach (var (region, part) in plan.Regions)
            {
                Assert.Equal(part, Generator.Structures!.InRegion(region.X, region.Z));
                var taken = new HashSet<(int, int)>();
                foreach (var lot in plan.Lots.Where(l => (Region(l.X), Region(l.Z)) == region))
                    for (int x = 0; x < lot.SizeX; x++)
                    for (int z = 0; z < lot.SizeZ; z++) Assert.True(taken.Add((lot.X + x, lot.Z + z)));
                foreach (var site in part.Sites)
                {
                    string use = site.Structure.Definition.City ?? "garden", name = $"{site.Structure.Definition.Name} at {site.X} {site.Z}";
                    for (int x = site.X; x < site.X + site.SizeX; x++)
                    for (int z = site.Z; z < site.Z + site.SizeZ; z++)
                    {
                        Assert.True(taken.Add((x, z)), name);
                        Assert.True((Region(x), Region(z)) == region, name);
                        if (use is CityUse.Pier or CityUse.Boat) continue;
                        int ground = Generator.GroundAt(x, z);
                        Assert.True(ground >= Generator.WaterAt(x, z), name);
                        Assert.True(ground >= site.GroundY - site.Foundation, name); // Nothing hangs in the air.
                        if (CityUse.AlongStreets.Contains(use)) Assert.False(Generator.OnPath(x, z), name);
                    }
                }
            }
    }

    [Fact]
    public void OneWalksFromTheMarketToEveryDoorAndOutOfTheCity()
    {
        foreach (var (place, plan) in Cities())
        {
            var streets = plan.Regions.Values.SelectMany(r => r.Path).ToDictionary(p => p.Key, p => p.Value);
            var built = plan.Sites.Where(s => s.Structure.Definition.City != CityUse.Gate).SelectMany(s => Enumerable.Range(0, s.SizeX * s.SizeZ)
                .Select(i => (s.X + i % s.SizeX, s.Z + i / s.SizeX))).ToHashSet();
            var start = (X: plan.Market.X, Z: plan.Market.Z);
            var reached = new HashSet<(int X, int Z)> { start };
            var open = new Queue<(int X, int Z)>(reached);
            while (open.TryDequeue(out var at))
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    (int X, int Z) next = (WorldWrap.Block(at.X + dx), WorldWrap.Block(at.Z + dz));
                    if (streets.TryGetValue(next, out int y) && !built.Contains(next) && Math.Abs(y - streets[at]) <= 1 && reached.Add(next)) open.Enqueue(next);
                }
            var homes = plan.Sites.Where(s => s.Structure.Definition.Inhabited).ToArray();
            int doors = homes.Count(s => s.Front(s.Structure.Definition.SizeX / 2, 1) is var (x, z) && reached.Contains((s.X + x, s.Z + z)));
            Assert.True(doors >= 0.95 * homes.Length, $"{doors} of {homes.Length} at {_atlas.Grid.Block(place.Point)}");
            foreach (var gate in plan.Sites.Where(s => s.Structure.Definition.City == CityUse.Gate))
            {
                var (x, z) = gate.Front(gate.Structure.Definition.SizeX / 2, 3);
                Assert.True(reached.Contains((gate.X + x, gate.Z + z)), $"gate at {gate.X} {gate.Z}");
            }
        }
    }

    [Fact]
    public void StreetsAreCobbled_AndTheBlocksOfTheWallAreInTheWorld()
    {
        var (_, plan) = Cities()[0];
        ushort street = _session.BlockRegistry.GetRoleBlock(EdwinCraft.Core.Blocks.BlockRoles.Street);
        ushort At(int x, int y, int z) => Generator.GenerateChunk(ChunkData.WorldToChunkCoord(x, y, z)).GetBlock(x & 15, y & 15, z & 15);
        var market = plan.Market;
        int ground = Generator.GroundAt(market.X, market.Z);
        Assert.Equal(street, At(market.X, ground, market.Z));
        foreach (var wall in plan.Sites.Where(s => s.Structure.Definition.City == CityUse.Wall).Take(5))
            for (int y = 0; y < wall.Structure.Definition.SizeY; y++)
                if (wall.At(0, y, 0) is > 0 and var id) Assert.Equal(id, At(wall.X, wall.FloorY + y, wall.Z));
    }

    [Fact]
    public void EveryoneGetsTheSameCity()
    {
        using var other = NewSession();
        var place = Cities()[^1].Place;
        // Asked for in another order: one of its regions first.
        var (x, z) = _atlas.Grid.Block(place.Point);
        _ = other.TerrainGenerator.Structures!.InRegion(Region(x), Region(z));
        string Text(TerrainGenerator generator) => string.Join('\n', generator.Structures!.CityOf(place)!.Sites.Select(s => $"{s.Structure.Definition.Name} {s.X} {s.FloorY} {s.Z} {s.Turns} {s.Seed}").Order());
        Assert.Equal(Text(Generator), Text(other.TerrainGenerator));
    }

    [Fact]
    public void OnlyCitiesHaveTheirBuildings()
    {
        foreach (var place in _atlas.Places.Where(p => p.Kind is PlaceKind.Town or PlaceKind.Village or PlaceKind.Outpost))
        {
            Assert.Null(Generator.Structures!.CityOf(place));
            var (x, z) = _atlas.Grid.Block(place.Point);
            Assert.All(Generator.Structures!.InRegion(Region(x), Region(z)).Sites, s => Assert.Null(s.Structure.Definition.City));
        }
    }

    [Fact]
    public void AVariantIsTheSameBuildingForAnotherBiome()
    {
        const string hut = """
            { "city": "house", "biomes": ["meadow", "forest"], "foundation": "core:stone", "blocks": { "#": "core:dirt", "w": "core:stone" },
              "variants": { "Autumn": { "biomes": ["autumn"], "foundation": "core:sand", "blocks": { "#": "core:sand" } } }, "layers": [["#w"]] }
            """;
        var all = StructureDefinition.ParseAll("hut", hut);
        Assert.Equal(["hut", "hut@autumn"], all.Select(d => d.Name));
        Assert.Equal(["core:sand", "core:stone"], all[1].Cells);
        Assert.Equal(("core:stone", "core:sand"), (all[0].Foundation, all[1].Foundation));
        Assert.Equal([Biome.Autumn], all[1].Biomes);
        // Autumn is of the family of the forest, but it has its own.
        Assert.DoesNotContain(Biome.Autumn, all[0].Biomes);
        Assert.Contains("needs biomes", Assert.Throws<InvalidDataException>(() => StructureDefinition.ParseAll("a", hut.Replace("\"biomes\": [\"autumn\"], ", ""))).Message);
        Assert.Contains("city", Assert.Throws<InvalidDataException>(() => StructureDefinition.Parse("a", hut.Replace("\"city\"", "\"landmark\": true, \"city\""))).Message);
    }

    [Fact]
    public void AWallGoesOnFromPieceToPiece()
    {
        var pattern = Structure.Resolve([StructureDefinition.Parse("wall", """
            { "city": "wall", "foundation": "core:stone", "blocks": { "a": "core:dirt", "b": "core:stone", "c": "core:sand" }, "layers": [["abc"], ["a.."]] }
            """)], _session.BlockRegistry)[0];
        var piece = pattern.Repeated(2, 5);
        Assert.Equal((5, 2, 1), (piece.Definition.SizeX, piece.Definition.SizeY, piece.Definition.SizeZ));
        for (int turns = 0; turns < 4; turns++)
            for (int x = 0; x < 5; x++)
            for (int y = 0; y < 2; y++) Assert.Equal(pattern.At((x + 2) % 3, y, 0, turns), piece.At(x, y, 0, turns));
    }
}
