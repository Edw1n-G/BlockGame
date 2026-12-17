using EdwinCraft.Core.Terrain.Generation;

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
        for (int z = -4000; z < 4000; z += 37)
        {
            var biome = Biomes.At(seed, x, z);
            counts[biome] = counts.GetValueOrDefault(biome) + 1;
            total++;
        }
        string shares = string.Join(", ", counts.OrderBy(p => p.Key).Select(p => $"{p.Key} {100.0 * p.Value / total:F1}%"));
        foreach (Biome biome in Enum.GetValues<Biome>())
        {
            double share = 100.0 * counts.GetValueOrDefault(biome) / total;
            Assert.True(share is >= 6 and <= 45, shares);
        }
    }

    [Fact]
    public void BiomesAreDeterministicAndRegional()
    {
        Assert.Equal(Biomes.At(5, 123, -456), Biomes.At(5, 123, -456));
        // Neighbouring columns almost always share a biome (regions, not noise speckle).
        int changes = 0;
        for (int x = -2000; x < 2000; x++)
            if (Biomes.At(3, x, 77) != Biomes.At(3, x + 1, 77)) changes++;
        Assert.InRange(changes, 2, 60);
    }

    [Fact]
    public void ClassificationCorners()
    {
        Assert.Equal(Biome.Snowy, Biomes.Classify(0.2f, 0.5f));
        Assert.Equal(Biome.Desert, Biomes.Classify(0.8f, 0.3f));
        Assert.Equal(Biome.Forest, Biomes.Classify(0.5f, 0.7f));
        Assert.Equal(Biome.Plains, Biomes.Classify(0.5f, 0.3f));
        Assert.Equal(Biome.Meadow, Biomes.Classify(0.5f, 0.5f));
        Assert.Equal(0, Biomes.TreeChance(Biome.Desert));
    }
}

public class BiomeGenerationTests
{
    [Theory]
    [InlineData(Biome.Desert)]
    [InlineData(Biome.Snowy)]
    public void SurfaceBlocksFollowTheBiome(Biome wanted)
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings { Seed = 1 });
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
        ushort cactus = registry.GetBlockId("core:thorny_cactus"), sand = registry.GetBlockId("core:sand");
        int desertCacti = 0;
        for (int cx = -20; cx <= 20; cx += 2)
        for (int cz = -20; cz <= 20; cz += 2)
        for (int cy = 0; cy <= 3; cy++)
        {
            var chunk = session.TerrainGenerator.GenerateChunk(new EdwinCraft.Core.Common.ChunkCoord(cx, cy, cz, 0));
            for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) for (int y = 1; y < 16; y++)
            {
                if (chunk.GetBlock(x, y, z) != cactus || chunk.GetBlock(x, y - 1, z) == cactus) continue;
                Assert.Equal(sand, chunk.GetBlock(x, y - 1, z));
                Assert.Equal(Biome.Desert, Biomes.At(1, cx * 16 + x, cz * 16 + z));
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
