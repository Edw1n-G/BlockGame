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
                if (session.TerrainGenerator.Structures!.InRegion(x, z) is { } site) sites.Add(site);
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
            var expected = structure.Cells.Order().ToArray();
            for (int turns = 0; turns < 4; turns++)
            {
                var site = new StructureSite(structure, 0, 0, 0, turns, 1);
                var cells = new List<int>();
                for (int x = 0; x < site.SizeX; x++) for (int z = 0; z < site.SizeZ; z++) for (int y = 0; y <= site.MaxY; y++)
                    cells.Add(site.At(x, y, z));
                Assert.Equal(expected, cells.Order());
            }
        }
    }

    [Fact]
    public void HousesStandOnLevelGroundInsideTheirRegion_WithoutTreesInThem()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var generator = session.TerrainGenerator;
        var sites = Sites(session);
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
                if (site.At(x, 0, z) < 0) continue;
                Assert.NotEqual(0, Block(generator, site.X + x, site.FloorY - 1, site.Z + z));
                for (int y = 0; y <= site.MaxY - site.FloorY; y++)
                    if (site.At(x, y, z) >= 0) Assert.Equal(site.At(x, y, z), Block(generator, site.X + x, site.FloorY + y, site.Z + z));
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
