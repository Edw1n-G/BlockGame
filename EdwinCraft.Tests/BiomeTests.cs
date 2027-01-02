using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

public class BiomeTests
{
    [Fact]
    public void EveryBiomeCoversAFairShareOfTheMap()
    {
        var counts = new Dictionary<Biome, int>();
        int total = 0;
        foreach (int seed in new[] { 1, 7, 42 })
        for (int x = -4000; x < 4000; x += 37)
        for (int z = -4000; z < 4000; z += 37, total++)
        {
            var biome = Biomes.At(seed, x, z);
            counts[biome] = counts.GetValueOrDefault(biome) + 1;
        }
        string shares = string.Join(", ", counts.OrderBy(p => p.Key).Select(p => $"{p.Key} {100.0 * p.Value / total:F1}%"));
        // Gloom lies only in the far lands of a planet.
        Assert.DoesNotContain(Biome.Gloom, counts.Keys);
        foreach (Biome biome in Enum.GetValues<Biome>().Where(b => b != Biome.Gloom))
            Assert.True(100.0 * counts.GetValueOrDefault(biome) / total is >= 2 and <= 25, shares);
    }

    [Fact]
    public void OnlyFittingBiomesMeet()
    {
        Biome[] warm = [Biome.Desert, Biome.Badlands, Biome.Savanna, Biome.Jungle, Biome.Swamp];
        Biome[] dry = [Biome.Desert, Biome.Badlands];
        for (int seed = 1; seed <= 6; seed++)
        for (int x = -3000; x < 3000; x += 6)
        for (int z = -3000; z < 3000; z += 150)
        {
            // Along one line, two blocks apart: nothing is thin enough to be jumped over.
            for (int step = 0; step < 6; step += 2)
            {
                Biome a = Biomes.At(seed, x + step, z), b = Biomes.At(seed, x + step + 2, z);
                if (a == b) continue;
                foreach (var (one, other) in new[] { (a, b), (b, a) })
                {
                    if (one == Biome.Snowy) Assert.Equal(Biome.Tundra, other);
                    if (one == Biome.Tundra) Assert.DoesNotContain(other, warm);
                    if (dry.Contains(one)) Assert.Contains(other, (Biome[])[Biome.Savanna, .. dry]);
                }
            }
        }
    }

    [Fact]
    public void AMixIsWholeAndFollowsTheBiome()
    {
        var random = new Random(3);
        for (int i = 0; i < 20_000; i++)
        {
            float t = random.NextSingle(), m = random.NextSingle(), v = random.NextSingle();
            var mix = Biomes.Mix(t, m, v);
            Assert.Equal(1, Enum.GetValues<Biome>().Sum(b => mix[b]), 0.001f);
            Assert.True(mix[Biomes.Classify(t, m, v)] > 0.1f, $"{t} {m} {v}");
        }
        Assert.Equal(1, Biomes.Mix(0.5f, 0.8f, 0.2f)[Biome.Forest]); // Far from every border.
    }

    [Fact]
    public void AForestThinsOutTowardsTheMeadow()
    {
        var species = TreeSpecies.LoadAll().Where(s => s.Layer == TreeLayer.Tree).ToArray();
        float Trees(float moisture) => species.Sum(s => s.DensityIn(Biomes.Mix(0.5f, moisture, 0.2f)));
        float forest = Trees(0.7f), meadow = Trees(0.5f), before = forest;
        Assert.True(forest > 3 * meadow);
        for (float moisture = 0.7f; moisture > 0.5f; moisture -= 0.005f)
        {
            float now = Trees(moisture);
            Assert.InRange(now, meadow - 0.001f, before + 0.001f);
            Assert.True(before - now < (forest - meadow) * 0.15f, $"a jump at {moisture}");
            before = now;
        }
    }

    [Fact]
    public void GroundsReachIntoEachOtherAtABorderOnly()
    {
        var settings = new GameSettings { Seed = 1 };
        int differs = 0, total = 0;
        for (int x = -3000; x < 3000; x += 7)
        for (int z = -3000; z < 3000; z += 61, total++)
        {
            Biome biome = Biomes.At(settings, x, z), ground = Biomes.GroundAt(settings, x, z);
            if (biome == ground) continue;
            differs++;
            Assert.True(Biomes.MixAt(settings, x, z)[ground] > 0, $"{ground} in {biome} at {x} {z}");
        }
        Assert.InRange(100.0 * differs / total, 2, 20);
        settings.Biomes = false;
        Assert.Equal(Biome.Meadow, Biomes.At(settings, 100, 100));
        Assert.Equal(Biome.Meadow, Biomes.GroundAt(settings, 100, 100));
    }

    [Fact]
    public void BiomesAreDeterministicAndRegional()
    {
        Assert.Equal(Biomes.At(5, 123, -456), Biomes.At(5, 123, -456));
        // Neighbouring columns almost always share a biome (regions, not noise speckle).
        int changes = 0;
        for (int x = -2000; x < 2000; x++)
            if (Biomes.At(3, x, 77) != Biomes.At(3, x + 1, 77)) changes++;
        Assert.InRange(changes, 2, 80);
    }

    [Fact]
    public void ClassificationCorners()
    {
        Assert.Equal(Biome.Snowy, Biomes.Classify(0.2f, 0.5f, 0.2f));
        Assert.Equal(Biome.Tundra, Biomes.Classify(0.38f, 0.5f, 0.2f));
        Assert.Equal(Biome.Desert, Biomes.Classify(0.8f, 0.3f, 0.2f));
        Assert.Equal(Biome.Forest, Biomes.Classify(0.5f, 0.7f, 0.2f));
        Assert.Equal(Biome.Plains, Biomes.Classify(0.5f, 0.3f, 0.2f));
        Assert.Equal(Biome.Meadow, Biomes.Classify(0.5f, 0.5f, 0.2f));
        Assert.Equal(0, Biomes.TreeChance(Biome.Desert));
    }
}

public class BiomeFileTests
{
    private static readonly Biome[] Added = Enum.GetValues<Biome>().Where(b => Biomes.Family(b) != b).ToArray();

    [Fact]
    public void AFamilyNameInAFileMeansAllItsMembers()
    {
        Assert.Equal([Biome.Desert, Biome.Badlands], Biomes.Named([Biome.Desert]).Order());
        Assert.Equal([Biome.Swamp], Biomes.Named([Biome.Swamp]));
        Assert.Equal(PrecipitationKind.None, Precipitation.At(Biome.Badlands, 10));
        Assert.Equal(PrecipitationKind.Rain, Precipitation.At(Biome.Savanna, 10));
        Assert.True(new EdwinCraft.Core.Characters.NpcTraits { Biomes = [Biome.Forest] }.SpawnsIn(Biome.Jungle));
    }

    [Fact]
    public void EveryAddedBiomeHasItsOwnGroundAndPlants()
    {
        using var session = new EngineSession(new GameSettings());
        var surfaces = BiomeSurface.Resolve(BiomeSurfaceDefinition.Shipped, session.BlockRegistry);
        var species = TreeSpecies.LoadAll();
        Assert.True(species.Count <= PlantSprites.MaxCount / (PlantSprites.StageMaturity.Length * PlantSprites.Variants), "more species than distant plants have pictures for");
        foreach (var biome in Enum.GetValues<Biome>())
        {
            Assert.Equal(Added.Contains(biome), surfaces[(int)biome] != null);
            if (Added.Contains(biome)) Assert.Contains(species, s => s.DensityIn(biome) > 0 || s.Habitat?.Land == biome);
        }
        Assert.Contains("only", Assert.Throws<InvalidDataException>(() => BiomeSurfaceDefinition.Parse("desert", "{}")).Message);
        Assert.Contains("layer", Assert.Throws<InvalidDataException>(() => BiomeSurfaceDefinition.Parse("swamp", """{ "layers": [{ "height": 3 }] }""")).Message);
    }

    [Fact]
    public void BadlandsShowTheSameLayersInEveryChunkAndLevel()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Structures = false, Caves = false });
        var generator = session.TerrainGenerator;
        ushort stone = session.BlockRegistry.RequireRoleBlock(BlockRoles.Stone);
        var layers = BiomeSurface.Resolve(BiomeSurfaceDefinition.Shipped, session.BlockRegistry)[(int)Biome.Badlands]!;
        int rock = 0;
        // Around 2600 / -1440 all is badlands.
        for (int cx = 160; cx < 165; cx++) for (int cz = -92; cz < -88; cz++) for (int cy = 0; cy < 5; cy++)
        {
            var near = generator.GenerateChunk(new ChunkCoord(cx, cy, cz, 0));
            var far = generator.GenerateChunk(new ChunkCoord(cx >> 1, cy >> 1, cz >> 1, 1));
            for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            {
                ushort block = near.GetBlock(x, y, z);
                Assert.NotEqual(stone, block);
                if (!layers.Layers.Contains(block)) continue;
                rock++;
                Assert.Equal(layers.RockAt(cy * 16 + y), block);
                if ((x | y | z) % 2 == 0 && far.GetBlock((cx & 1) * 8 + x / 2, (cy & 1) * 8 + y / 2, (cz & 1) * 8 + z / 2) is var same && layers.Layers.Contains(same))
                    Assert.Equal(block, same);
            }
        }
        Assert.True(rock > 5000, $"{rock} blocks of layered rock");
    }
}

public class BiomeGenerationTests
{
    [Theory]
    [InlineData(Biome.Desert)]
    [InlineData(Biome.Snowy)]
    public void SurfaceBlocksFollowTheBiome(Biome wanted)
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld });
        var registry = session.BlockRegistry;
        ushort expected = registry.GetBlockId(wanted == Biome.Desert ? "core:sand" : "core:snow");
        ushort grass = registry.GetBlockId("core:grass");
        int matching = 0, grassTops = 0;
        // Chunk columns whose centre lies in the wanted biome, near the origin.
        for (int cx = -40; cx <= 40 && matching < 50; cx += 3)
        for (int cz = -40; cz <= 40 && matching < 50; cz += 3)
        {
            if (Biomes.At(1, cx * 16 + 8, cz * 16 + 8) != wanted) continue;
            for (int cy = 0; cy <= 4; cy++)
            {
                var chunk = session.TerrainGenerator.GenerateChunk(new EdwinCraft.Core.Common.ChunkCoord(cx, cy, cz, 0));
                for (int y = 0; y < 15; y++)
                {
                    ushort block = chunk.GetBlock(8, y, 8), above = chunk.GetBlock(8, y + 1, 8);
                    if (above != 0 || block == 0) continue;
                    if (block == expected) matching++;
                    if (block == grass) grassTops++;
                }
            }
        }
        Assert.True(matching > 5, $"Expected {wanted} tops, found {matching}.");
        Assert.Equal(0, grassTops);
    }
}

public class PineTests
{
    [Fact]
    public void SnowyBiomesGrowTallTreesOnSnow()
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings { Seed = 1, NaturalTrees = false });
        var registry = session.BlockRegistry;
        ushort log = registry.GetBlockId("core:tree_log"), snow = registry.GetBlockId("core:snow");
        int pines = 0;
        for (int cx = -40; cx <= 40 && pines < 3; cx++)
        for (int cz = -40; cz <= 40 && pines < 3; cz++)
        {
            if (Biomes.At(1, cx * 16 + 8, cz * 16 + 8) != Biome.Snowy) continue;
            for (int cy = 0; cy <= 3; cy++)
            {
                var chunk = session.TerrainGenerator.GenerateChunk(new EdwinCraft.Core.Common.ChunkCoord(cx, cy, cz, 0));
                for (int x = 2; x < 14; x++) for (int z = 2; z < 14; z++) for (int y = 1; y < 10; y++)
                {
                    if (chunk.GetBlock(x, y, z) != log || chunk.GetBlock(x, y - 1, z) != snow) continue;
                    int height = 0;
                    while (y + height < 16 && chunk.GetBlock(x, y + height, z) == log) height++;
                    Assert.InRange(height, 6, 7);
                    pines++;
                }
            }
        }
        Assert.True(pines >= 3, $"Expected pines on snow, found {pines}.");
    }
}

public class CactusTests
{
    [Fact]
    public void DesertsGrowShortCactiOnSandAndNowhereElse()
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings { Seed = 1 });
        var registry = session.BlockRegistry;
        ushort cactus = registry.GetBlockId("core:thorny_cactus"), sand = registry.GetBlockId("core:sand"), redSand = registry.GetBlockId("core:red_sand");
        int desertCacti = 0;
        for (int cx = -20; cx <= 20; cx += 2)
        for (int cz = -20; cz <= 20; cz += 2)
        for (int cy = 0; cy <= 3; cy++)
        {
            var chunk = session.TerrainGenerator.GenerateChunk(new EdwinCraft.Core.Common.ChunkCoord(cx, cy, cz, 0));
            for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) for (int y = 1; y < 16; y++)
            {
                if (chunk.GetBlock(x, y, z) != cactus || chunk.GetBlock(x, y - 1, z) == cactus) continue;
                var biome = Biomes.At(session.Settings, cx * 16 + x, cz * 16 + z);
                Assert.True(biome is Biome.Desert or Biome.Badlands);
                Assert.Contains(chunk.GetBlock(x, y - 1, z), biome == Biome.Desert ? [sand] : new[] { sand, redSand });
                int height = 0;
                while (y + height < 16 && chunk.GetBlock(x, y + height, z) == cactus) height++;
                Assert.InRange(height, 2, 4);
                desertCacti++;
            }
        }
        Assert.True(desertCacti >= 3, $"Expected cacti in the desert around the origin, found {desertCacti}.");
    }

    [Fact]
    public void NoCactiWithoutBiomes()
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings { Seed = 1, Biomes = false });
        ushort cactus = session.BlockRegistry.GetBlockId("core:thorny_cactus");
        for (int cx = -4; cx <= 4; cx++)
        for (int cz = -4; cz <= 4; cz++)
        {
            var chunk = session.TerrainGenerator.GenerateChunk(new EdwinCraft.Core.Common.ChunkCoord(cx, 0, cz, 0));
            Assert.DoesNotContain(cactus, chunk.Blocks ?? []);
        }
    }
}
