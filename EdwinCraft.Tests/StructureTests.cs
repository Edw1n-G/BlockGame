using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

public class StructureTests
{
    private const string Hut = """
        { "decay": 0, "biomes": ["meadow"], "foundation": "core:stone", "blocks": { "#": "core:dirt" },
          "layers": [["###", "## "], ["#.#", "..#"]] }
        """;

    private static List<StructureSite> Sites(EngineSession session, int regions = 8)
    {
        var sites = new List<StructureSite>();
        for (int x = -regions; x < regions; x++)
            for (int z = -regions; z < regions; z++)
                sites.AddRange(session.TerrainGenerator.Structures!.InRegion(x, z).Sites);
        return sites;
    }

    [Fact]
    public void FilesAreReadLayerByLayer_AndMistakesAreNamed()
    {
        var hut = StructureDefinition.Parse("hut", Hut);
        Assert.Equal((3, 2, 2), (hut.SizeX, hut.SizeY, hut.SizeZ));
        string? At(int x, int y, int z) => hut.Cells[(x * hut.SizeY + y) * hut.SizeZ + z];
        Assert.Equal("core:dirt", At(1, 0, 1));
        Assert.Null(At(2, 0, 1));
        Assert.Equal("", At(1, 1, 0));
        Assert.Contains("'#'", Assert.Throws<InvalidDataException>(() => StructureDefinition.Parse("a", Hut.Replace("\"#\":", "\"x\":"))).Message);
        Assert.Contains("layer 1", Assert.Throws<InvalidDataException>(() => StructureDefinition.Parse("a", Hut.Replace("\"..#\"", "\"..\""))).Message);
        Assert.Contains("lava land", Assert.Throws<InvalidDataException>(() => StructureDefinition.Parse("a", Hut.Replace("meadow", "lava land"))).Message);
    }

    [Fact]
    public void AStructureWithUnknownBlocksIsLeftOut()
    {
        using var session = new EngineSession(new GameSettings());
        Assert.Single(Structure.Resolve([StructureDefinition.Parse("a", Hut)], session.BlockRegistry));
        Assert.Empty(Structure.Resolve([StructureDefinition.Parse("a", Hut.Replace("core:dirt", "core:cheese"))], session.BlockRegistry));
        Assert.Equal(StructureDefinition.Shipped.Count, Structure.Resolve(StructureDefinition.Shipped, session.BlockRegistry).Count);
    }

    [Fact]
    public void TurningKeepsEveryBlock()
    {
        using var session = new EngineSession(new GameSettings());
        foreach (var structure in Structure.Resolve(StructureDefinition.Shipped, session.BlockRegistry).Where(s => s.Definition.Decay == 0))
        {
            // Stairs turn with the building, so only their kind stays.
            int Kind(int id) => id > 0 && session.BlockRegistry.StairsOf((ushort)id) is { } stairs ? stairs.Item : id;
            var expected = structure.Cells.Select(Kind).Order().ToArray();
            for (int turns = 0; turns < 4; turns++)
            {
                var site = new StructureSite(structure, 0, 0, 0, turns, 1);
                var cells = new List<int>();
                for (int x = 0; x < site.SizeX; x++) for (int z = 0; z < site.SizeZ; z++) for (int y = 0; y <= site.MaxY; y++)
                    cells.Add(Kind(site.At(x, y, z)));
                Assert.Equal(expected, cells.Order());
            }
        }
    }

    [Fact]
    public void StairsTurnWithTheBuilding()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        // A step leading up to a block behind it, in all four turns.
        var definition = StructureDefinition.Parse("steps", """
            { "foundation": "core:stone", "blocks": { "s": "core:stone_stairs_plus_z", "#": "core:stone" }, "layers": [["s.", "#."]] }
            """);
        var structure = Assert.Single(Structure.Resolve([definition], registry));
        for (int turns = 0; turns < 4; turns++)
        {
            var site = new StructureSite(structure, 0, 0, 0, turns, 1);
            (int X, int Z) Find(Func<ushort, bool> what)
            {
                for (int x = 0; x < 2; x++) for (int z = 0; z < 2; z++) if (what((ushort)site.At(x, 0, z))) return (x, z);
                throw new InvalidOperationException("not found");
            }
            var step = Find(id => registry.StairsOf(id) != null);
            var block = Find(id => id != 0 && registry.StairsOf(id) == null);
            var expected = (block.X - step.X, block.Z - step.Z) switch
            {
                (1, 0) => BlockShape.StairsPlusX, (-1, 0) => BlockShape.StairsMinusX, (0, 1) => BlockShape.StairsPlusZ, _ => BlockShape.StairsMinusZ
            };
            Assert.Equal(expected, registry.ShapeOf((ushort)site.At(step.X, 0, step.Z)));
        }
    }

    [Fact]
    public void HousesStandOnLevelGroundInsideTheirRegion_WithoutTreesInThem()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var generator = session.TerrainGenerator;
        var sites = Sites(session);
        Assert.DoesNotContain(sites, s => s.Structure.Definition.Garden && generator.Structures!.InRegion(s.X >> 7, s.Z >> 7).Path.Count == 0);
        Assert.InRange(sites.Count, 8, 128);
        Assert.True(sites.Select(s => s.Structure.Definition.Name).Distinct().Count() >= 4);
        foreach (var site in sites)
        {
            Assert.Equal(site.X >> 7, (site.X + site.SizeX - 1) >> 7);
            Assert.Equal(site.Z >> 7, (site.Z + site.SizeZ - 1) >> 7);
            Assert.True(site.FloorY > TerrainGenerator.SeaLevel);
            // The blocks in the world are the ones of the building, across all chunks it touches, with ground below.
            for (int x = 0; x < site.SizeX; x++) for (int z = 0; z < site.SizeZ; z++)
            {
                bool floor = site.At(x, 0, z) >= 0; // Beside it stands only an overhanging roof.
                if (floor) Assert.NotEqual(0, Block(generator, site.X + x, site.FloorY - 1, site.Z + z));
                for (int y = 0; y <= site.MaxY - site.FloorY; y++)
                    if (site.At(x, y, z) is var id && (id > 0 || floor && id == 0)) Assert.Equal(site.At(x, y, z), Block(generator, site.X + x, site.FloorY + y, site.Z + z));
            }
        }

        var plants = new VegetationGenerator(generator, TreeSpecies.LoadAll());
        var first = sites[0];
        foreach (var plant in plants.Generate(VegetationTile.Of(first.X, first.FloorY, first.Z)))
            Assert.False(first.Meets(plant.X, plant.Y, plant.Z, plant.X, plant.Y, plant.Z));
    }

    [Fact]
    public void RuinsHaveNoBlocksInTheAir_AndEachIsBrokenDifferently()
    {
        using var session = new EngineSession(new GameSettings());
        foreach (var structure in Structure.Resolve(StructureDefinition.Shipped, session.BlockRegistry).Where(s => s.Definition.Decay > 0))
        {
            int Count(ulong seed)
            {
                var site = new StructureSite(structure, 0, 0, 0, 0, seed);
                int blocks = 0;
                for (int x = 0; x < site.SizeX; x++) for (int z = 0; z < site.SizeZ; z++) for (int y = 1; y <= site.MaxY; y++)
                {
                    if (site.At(x, y, z) <= 0) continue;
                    blocks++;
                    Assert.True(y == 1 || site.At(x, y - 1, z) > 0, $"{structure.Definition.Name} {x},{y},{z}");
                }
                return blocks;
            }
            Assert.NotEqual(Count(1), Count(2));
            Assert.InRange(Count(3), 10, structure.Cells.Count(id => id > 0) - 10);
        }
    }

    [Fact]
    public void VillagesHaveHousesJoinedByPathsOneCanWalk()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var generator = session.TerrainGenerator;
        ushort pathBlock = session.BlockRegistry.GetRoleBlock(BlockRoles.Path);
        var plants = new VegetationGenerator(generator, TreeSpecies.LoadAll());
        int villages = 0, gardens = 0;
        for (int rx = -10; rx < 10; rx++) for (int rz = -10; rz < 10; rz++)
        {
            var region = generator.Structures!.InRegion(rx, rz);
            if (region.Path.Count == 0) { Assert.True(region.Sites.Length <= 1); continue; }
            villages++;
            gardens += region.Sites.Count(s => s.Structure.Definition.Garden);
            Assert.InRange(region.Sites.Count(s => s.Residence is not null), VillagePlanner.MinHouses, VillagePlanner.MaxHouses);
            foreach (var a in region.Sites)
                foreach (var b in region.Sites)
                    Assert.True(a == b || !a.Meets(b.X - 1, -999, b.Z - 1, b.X + b.SizeX, 999, b.Z + b.SizeZ));

            // From one door along the path to all others, never climbing more than a block.
            (int X, int Z) Door(StructureSite s) { var (x, z) = s.Front(s.Structure.Definition.SizeX / 2, 1); return (s.X + x, s.Z + z); }
            var seen = new HashSet<(int X, int Z)> { Door(region.Sites[0]) };
            var next = new Queue<(int X, int Z)>(seen);
            while (next.TryDequeue(out var at))
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    if (region.Path.TryGetValue((at.X + dx, at.Z + dz), out int y) && Math.Abs(y - region.Path[at]) <= 1 && seen.Add((at.X + dx, at.Z + dz)))
                        next.Enqueue((at.X + dx, at.Z + dz));
            Assert.All(region.Sites, s => Assert.Contains(Door(s), seen));

            if (villages > 2) continue; // Building the chunks takes time; two villages show it.
            foreach (var ((x, z), y) in region.Path)
            {
                Assert.Equal((rx, rz), (x >> 7, z >> 7));
                Assert.Contains(Block(generator, x, y, z), new[] { pathBlock, (ushort)0 });
                Assert.Equal(0, Block(generator, x, y + 1, z));
            }
            foreach (var tile in region.Path.Select(p => VegetationTile.Of(p.Key.X, p.Value, p.Key.Z)).Distinct())
                foreach (var plant in plants.Generate(tile))
                    Assert.False(region.Path.TryGetValue((plant.X, plant.Z), out int y) && y + 1 == plant.Y, $"plant on the path at {plant.X} {plant.Z}");
        }
        Assert.InRange(villages, 5, 100);
        Assert.InRange(gardens, villages / 3, villages * VillagePlanner.MaxGardens);
    }

    [Fact]
    public void VillagesOfOlderWorldsStayWithoutFields()
    {
        using var now = new EngineSession(new GameSettings { Seed = 1 });
        using var before = new EngineSession(new GameSettings { Seed = 1, VillageFields = false });
        int fields = 0;
        for (int rx = -5; rx < 5; rx++) for (int rz = -5; rz < 5; rz++)
        {
            var old = before.TerrainGenerator.Structures!.InRegion(rx, rz).Sites;
            var sites = now.TerrainGenerator.Structures!.InRegion(rx, rz).Sites;
            fields += sites.Length - old.Length;
            Assert.DoesNotContain(old, s => s.Structure.Definition.Garden);
            Assert.Equal(sites.Where(s => !s.Structure.Definition.Garden).Select(s => (s.X, s.Z, s.Structure.Definition.Name)), old.Select(s => (s.X, s.Z, s.Structure.Definition.Name)));
        }
        Assert.True(fields > 0);
    }

    [Fact]
    public void FarTerrainShowsTheHouse()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        using var bare = new EngineSession(new GameSettings { Seed = 1, Structures = false });
        var site = Sites(session).First(s => s.Structure.Definition.Decay == 0 && s.SizeX > 7);
        for (int level = 1; level <= 3; level++)
        {
            int size = 16 << level;
            var node = new ChunkCoord(Math.DivRem(site.X, size).Quotient - (site.X < 0 ? 1 : 0), site.FloorY / size,
                Math.DivRem(site.Z, size).Quotient - (site.Z < 0 ? 1 : 0), (byte)level);
            Assert.True(session.TerrainGenerator.Structures!.AnyWithin(node));
            Assert.NotEqual(bare.TerrainGenerator.GenerateChunk(node).Blocks, session.TerrainGenerator.GenerateChunk(node).Blocks);
        }
    }

    [Fact]
    public void OnlyNewWorldsGetHouses_AndServersCompareThem()
    {
        Assert.True(new GameSettings().Structures);
        Assert.False(EdwinCraft.Benchmarks.Workloads.WorkloadCatalog.Settings().Structures);
        var settings = new GameSettings();
        (WorldManifest.From(settings) with { Structures = null }).ApplyTo(settings);
        Assert.False(settings.Structures);
        using var session = new EngineSession(settings);
        Assert.Null(session.TerrainGenerator.Structures);
        Assert.Contains("igloo", BlockManifest.From(session.BlockRegistry).CanonicalText);
    }

    private readonly Dictionary<ChunkCoord, ChunkData> _chunks = [];
    private ushort Block(TerrainGenerator generator, int x, int y, int z)
    {
        var coord = ChunkData.WorldToChunkCoord(x, y, z);
        if (!_chunks.TryGetValue(coord, out var chunk)) _chunks[coord] = chunk = generator.GenerateChunk(coord);
        return chunk.GetBlock(x & 15, y & 15, z & 15);
    }
}
