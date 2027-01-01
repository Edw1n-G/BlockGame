using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

/// <summary>Snow, deserts, plants and animals of a world with a planet, on a coarse map.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class PlanetClimateTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private const int Seed = 7;

    public sealed class Planet
    {
        public readonly PlanetAtlas Atlas = new PlanetBuilder(Seed, 256).Build();
    }

    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private TerrainGenerator Generator => _session.TerrainGenerator;
    private PlanetClimate Climate => Generator.Biomes.Climate!;

    public PlanetClimateTests(Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = Seed, PlanetMap = true, Structures = false, Caves = false /* a cave may open where a test looks */, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private IEnumerable<int> Land => Enumerable.Range(0, _atlas.Grid.Count).Where(p => !_atlas.IsSea(p) && _atlas.HeightAt(p) > 4);

    private ushort TopAt(int x, int z, out int y)
    {
        y = Generator.GroundAt(x, z);
        var coord = ChunkData.WorldToChunkCoord(x, y, z);
        return Generator.GenerateChunk(coord).Blocks[ChunkData.ToIndex(x & 15, y & 15, z & 15)];
    }

    [Fact]
    public void GiantTreesStandInEveryGiantForest()
    {
        var species = TreeSpecies.LoadAll();
        var generator = new VegetationGenerator(Generator, species);
        var forests = _atlas.Places.Where(p => p.Kind == PlaceKind.GiantForest).ToArray();
        Assert.Equal(Wonders.GiantForests, forests.Length);
        foreach (var forest in forests)
        {
            var (x, z) = _atlas.Grid.Block(forest.Point);
            int giants = 0, size = VegetationTile.Size, ground = Generator.GroundAt(x, z);
            for (int tx = -1; tx <= 1; tx++)
            for (int tz = -1; tz <= 1; tz++)
            for (int ty = -1; ty <= 1; ty++)
                giants += generator.Generate(new VegetationTile((int)MathF.Floor(x / (float)size) + tx, ground / size + ty, Math.DivRem(z - ((z % size + size) % size), size).Quotient + tz))
                    .Count(plant => plant.Species.Habitat!.GiantForest > 0);
            Assert.True(giants > 9 * size * size / 1000, $"{giants} giant trees at {x} {z}, {_atlas.TemperatureAt(forest.Point)} degrees");
        }
    }

    [Fact]
    public void SnowLiesWhereItIsColdAndSandWhereItIsHotAndDry()
    {
        var registry = _session.BlockRegistry;
        ushort snow = registry.GetRoleBlock(BlockRoles.Snow), sand = registry.GetRoleBlock(BlockRoles.Sand), grass = registry.GetRoleBlock(BlockRoles.Grass);
        int snowy = 0, sandy = 0, green = 0;
        foreach (int point in Land.Where(p => p % 23 == 0 && _atlas.SlopeAt(p) < 0.2f))
        {
            var (x, z) = _atlas.Grid.Block(point);
            float temperature = _atlas.TemperatureAt(point), moisture = _atlas.MoistureAt(point);
            // The bed of a river is sand or earth in every climate.
            if (Generator.WaterAt(x, z) != PlanetWater.None || Generator.IsCliff(x, z)) continue;
            ushort top = TopAt(x, z, out _);
            if (temperature < -4) { Assert.Equal(snow, top); snowy++; }
            if (temperature > 6) Assert.NotEqual(snow, top);
            if (temperature > 18 && moisture < 0.2f && top == sand) sandy++;
            if (moisture > 0.4f && temperature > 4) { Assert.NotEqual(sand, top); if (top == grass) green++; }
        }
        Assert.True(snowy > 20 && sandy > 5 && green > 20, $"{snowy} {sandy} {green}");
    }

    [Fact]
    public void NoCaveOpensTheGroundOfASwamp()
    {
        // Mud lies on a swamp and below it, and only what lies below may be carved: plants would hang over the hole.
        // The mouth of a cavern may lie there; no plant grows in one.
        using var caves = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = Seed, PlanetMap = true, Structures = false, Caverns = false, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
        ushort mud = caves.BlockRegistry.GetBlockId("core:mud");
        int swampy = 0;
        foreach (int point in Land.Where(p => _atlas.MoistureAt(p) > PlanetClimate.SwampMoisture && _atlas.SlopeAt(p) < 0.15f))
        {
            var (x, z) = _atlas.Grid.Block(point);
            if (TopAt(x, z, out int y) != mud) continue;
            var coord = ChunkData.WorldToChunkCoord(x, y, z);
            var whole = Generator.GenerateChunk(coord);
            var carved = caves.TerrainGenerator.GenerateChunk(coord);
            for (int dx = 0; dx < 16; dx++)
            for (int dz = 0; dz < 16; dz++)
            {
                int ground = Generator.GroundAt((coord.X << 4) + dx, (coord.Z << 4) + dz);
                if (ground >> 4 != coord.Y || whole.GetBlock(dx, ground & 15, dz) != mud) continue;
                Assert.Equal(mud, carved.GetBlock(dx, ground & 15, dz));
                swampy++;
            }
        }
        Assert.True(swampy > 5000, swampy.ToString());
    }

    [Fact]
    public void TheSnowLineFallsFromTheEquatorToThePoles()
    {
        float Mean(Func<float, bool> latitude) => Land.Where(p => latitude(_atlas.Grid.Latitude(_atlas.Grid.Row(p))))
            .Select(p => _atlas.Grid.Block(p)).Average(b => Climate.SnowLineAt(b.X, b.Z));
        float equator = Mean(l => l < 15), middle = Mean(l => l is > 40 and < 50), pole = Mean(l => l > 75);
        Assert.True(equator > 450 && middle is > 200 and < 450 && pole < 0, $"{equator} {middle} {pole}");
    }

    [Fact]
    public void AShowerBringsSnowAboveTheSnowLineAndNothingToDeserts()
    {
        var biomes = Generator.Biomes;
        var (x, z) = Land.Select(_atlas.Grid.Block).First(b => biomes.At(b.X, b.Z) == Biome.Forest);
        float line = biomes.SnowLineAt(x, z);
        Assert.Equal(PrecipitationKind.Rain, biomes.PrecipitationAt(new Vector3(x, line - 1, z)));
        Assert.Equal(PrecipitationKind.Snow, biomes.PrecipitationAt(new Vector3(x, line + 1, z)));
        (x, z) = Land.Select(_atlas.Grid.Block).First(b => biomes.At(b.X, b.Z) == Biome.Desert);
        Assert.Equal(PrecipitationKind.None, biomes.PrecipitationAt(new Vector3(x, 20, z)));
    }

    [Fact]
    public void ManyColumnsAtOnceGetTheSameAnswersAndTheBorderIsNoBorder()
    {
        var near = Generator.Biomes.Near();
        int half = PlanetBuilder.DefaultPeriod / 2;
        for (int x = -half - 40; x < -half + 40; x += 3)
        for (int z = 100; z < 400; z += 7)
        {
            Assert.Equal(Climate.BiomeAt(x, z), near.At(x, z));
            Assert.Equal(near.At(x, z), Climate.BiomeAt(x + 2 * half, z));
            Assert.Equal(Climate.SnowLineAt(x, z), Climate.SnowLineAt(x + 2 * half, z), 0.01f);
        }
    }

    [Fact]
    public void EveryTreeGrowsWhereItLikesToAndMoreStandBesideWater()
    {
        var trees = TreeSpecies.LoadAll().Where(s => s.Layer == TreeLayer.Tree).ToArray();
        var flora = new PlanetFlora(_atlas, trees);
        var sums = new float[trees.Length];
        var chances = new float[trees.Length];
        double bank = 0, dry = 0;
        int banks = 0, drys = 0;
        foreach (int point in Land)
        {
            var (x, z) = _atlas.Grid.Block(point);
            flora.At(x, z, chances);
            float total = chances.Sum();
            Assert.InRange(total, 0, flora.Most + 1e-4f);
            for (int i = 0; i < trees.Length; i++) sums[i] += chances[i];
            // The same rain and warmth, with and without a river.
            if (_atlas.RainAt(point) is < 0.5f or > 1.2f || _atlas.TemperatureAt(point) < 6 || _atlas.SlopeAt(point) > 0.2f) continue;
            if (_atlas.MoistureAt(point) - _atlas.RainAt(point) > 0.8f) (bank, banks) = (bank + total, banks + 1);
            else if (_atlas.MoistureAt(point) - _atlas.RainAt(point) < 0.05f) (dry, drys) = (dry + total, drys + 1);
        }
        Assert.All(trees.Zip(sums), t => Assert.True(t.Second > 0, t.First.Name));
        Assert.True(banks > 20 && drys > 20 && bank / banks > 1.5 * dry / drys, $"{bank / banks} {dry / drys}");
    }

    [Fact]
    public void PlantsStandOnlyWhereTheirRangesAllow()
    {
        var species = TreeSpecies.LoadAll();
        var generator = new VegetationGenerator(Generator, species);
        var plants = new List<GeneratedPlant>();
        foreach (int point in Land.Where(p => p % 1501 == 0))
        {
            var (x, z) = _atlas.Grid.Block(point);
            var tile = VegetationTile.Of(x, Generator.GroundAt(x, z), z);
            var here = generator.Generate(tile);
            Assert.Equal(here, new VegetationGenerator(Generator, species).Generate(tile));
            plants.AddRange(here);
        }
        Assert.True(plants.Count > 100, plants.Count.ToString());
        // Between two points of the map the climate changes a little. Floating islands warm what is on and below them.
        Assert.All(plants.Where(p => !_atlas.Islands.Meets(p.X - 64, p.Z - 64, 128)), p => Assert.InRange(_atlas.Temperature(p.X, p.Z), p.Species.Habitat!.Temperature![0] - 4, p.Species.Habitat.Temperature[3] + 4));
    }

    [Fact]
    public void AHabitatIsBestInTheMiddleOfItsRanges()
    {
        var habitat = new Habitat { Temperature = [0, 10, 20, 30], Moisture = [0, 1, 2, 3], Slope = 0.5f }.Checked();
        float At(float temperature, float moisture = 1.5f, float slope = 0) => habitat.Likes(new LocalValues(temperature, moisture, slope, 0, 0));
        Assert.Equal(1, At(15));
        Assert.Equal(0.5f, At(5));
        Assert.Equal(0.5f, At(25));
        Assert.Equal(0, At(-1));
        Assert.Equal(0, At(31));
        Assert.Equal(0.25f, At(5, 0.25f)); // The worst value decides.
        Assert.Equal(0, At(15, slope: 0.6f));
        Assert.Throws<FormatException>(() => new Habitat { Temperature = [1, 2, 3] }.Checked());
        Assert.Throws<FormatException>(() => new Habitat { Moisture = [1, 3, 2, 4] }.Checked());
    }

    [Fact]
    public void AnimalsAppearMoreOftenWhereTheyLikeToBe()
    {
        var sheep = CharacterModel.Parse("""
            { "npc": { "biomes": ["desert"], "animal": true, "habitat": { "temperature": [0, 10, 20, 30] } },
              "parts": [ { "name": "body", "shapes": [ { "type": "ball", "center": [0, 0, 0], "radius": 0.5 } ] } ] }
            """, "sheep");
        NpcPopulation At(float temperature) => new([sheep], (_, _, _) => false, (_, _, _) => false, (_, _, _) => false, new Random(3),
            biomeAt: (_, _) => Biome.Meadow, valuesAt: (_, _) => new LocalValues(temperature, 1, 0, 0, 0));
        int Seen(NpcPopulation population) => Enumerable.Range(0, 1000).Count(_ => population.PickKind(Vector3.Zero) != null);
        Assert.Equal(1000, Seen(At(15)));
        Assert.InRange(Seen(At(3)), 230, 370);
        Assert.Equal(0, Seen(At(-5)));
    }

    /// <summary>Tiles keep only the species that grow in them, and the climate only what all make together.</summary>
    [Fact]
    public void WhatTheFloraKeepsAddsUp()
    {
        var species = TreeSpecies.LoadAll();
        PlanetFlora flora = new(_atlas, species), sums = new(_atlas, species, sumsOnly: true);
        var chances = new float[species.Count];
        int grown = 0;
        foreach (int point in Land.Where(p => p % 7 == 0))
        {
            var (x, z) = _atlas.Grid.Block(point);
            flora.At(x, z, chances);
            Assert.Equal(flora.TotalAt(point), chances.Sum(), 1e-4f);
            Assert.Equal(flora.TotalAt(point), sums.TotalAt(point));
            Assert.Equal(flora.LandAt(point), sums.LandAt(point));
            if (flora.TotalAt(point) > 0) grown++;
        }
        Assert.True(grown > 100, $"{grown} points with plants");
        Assert.Throws<InvalidOperationException>(() => sums.At(0, 0, chances));
    }
}
