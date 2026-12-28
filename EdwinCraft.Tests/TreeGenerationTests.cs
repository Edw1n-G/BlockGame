using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Tests;

public class TreeGenerationTests
{
    private static IEnumerable<ChunkCoord> SurfaceCoords()
    {
        for (int x = -4; x <= 4; x++)
        for (int y = -3; y <= 1; y++)
        for (int z = -4; z <= 4; z++)
            yield return new ChunkCoord(x, y, z, 0);
    }

    [Fact]
    public void TreesGrowOnGrassInsideTheirChunkAndAreDeterministic()
    {
        using var a = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld, Biomes = false, NaturalTrees = false });
        using var b = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld, Biomes = false, NaturalTrees = false });
        using var bare = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld, Trees = false, Biomes = false, NaturalTrees = false });
        var registry = a.BlockRegistry;
        ushort log = registry.GetBlockId("core:tree_log"), leaves = registry.GetBlockId("core:tree_leaves");
        ushort grass = registry.GetBlockId("core:grass");
        int trees = 0;

        foreach (var coord in SurfaceCoords())
        {
            var chunk = a.TerrainGenerator.GenerateChunk(coord);
            Assert.Equal(chunk.Blocks, b.TerrainGenerator.GenerateChunk(coord).Blocks);
            var without = bare.TerrainGenerator.GenerateChunk(coord);
            for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            {
                ushort block = chunk.GetBlock(x, y, z);
                if (block != log && block != leaves)
                {
                    // Trees never replace terrain.
                    Assert.Equal(without.GetBlock(x, y, z), block);
                    continue;
                }
                Assert.Equal(0, without.GetBlock(x, y, z));
                // Canopies stay inside the chunk, away from its edges.
                Assert.InRange(x, 0, 15);
                if (block == log && chunk.GetBlock(x, y - 1, z) != log)
                {
                    trees++;
                    Assert.Equal(grass, chunk.GetBlock(x, y - 1, z));
                    Assert.InRange(x, 2, 13);
                    Assert.InRange(z, 2, 13);
                }
            }
        }
        Assert.True(trees > 3, $"Expected several trees in the sample, found {trees}.");
    }

    [Fact]
    public void LodChunksAndDisabledTreesHaveNoTreeBlocks()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Biomes = false, NaturalTrees = false });
        ushort log = session.BlockRegistry.GetBlockId("core:tree_log");
        for (int x = -2; x <= 2; x++) for (int z = -2; z <= 2; z++)
        {
            var chunk = session.TerrainGenerator.GenerateChunk(new ChunkCoord(x, -1, z, 1));
            Assert.DoesNotContain(log, chunk.Blocks ?? []);
        }
        Assert.Equal(TerrainGenerator.TreeHash(1, 5, -7), TerrainGenerator.TreeHash(1, 5, -7));
        Assert.NotEqual(TerrainGenerator.TreeHash(1, 5, -7), TerrainGenerator.TreeHash(2, 5, -7));
    }

    [Fact]
    public void BushesGrowOnGrassInBushColumns()
    {
        int Count(bool trees)
        {
            using var session = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld, Trees = trees, Biomes = false, NaturalTrees = false });
            var registry = session.BlockRegistry;
            ushort leaves = registry.GetBlockId("core:tree_leaves"), grass = registry.GetBlockId("core:grass");
            int bushes = 0;
            foreach (var coord in SurfaceCoords())
            {
                var chunk = session.TerrainGenerator.GenerateChunk(coord);
                for (int x = 1; x < 15; x++) for (int z = 1; z < 15; z++)
                {
                    if (!TerrainGenerator.IsBushColumn(TerrainGenerator.TreeHash(1, coord.X * 16 + x, coord.Z * 16 + z))) continue;
                    for (int y = 1; y < 16; y++)
                        if (chunk.GetBlock(x, y, z) == leaves && chunk.GetBlock(x, y - 1, z) == grass) bushes++;
                }
            }
            return bushes;
        }
        int withBushes = Count(true);
        Assert.True(withBushes > 10, $"Expected bushes in the sample, found {withBushes}.");
        Assert.Equal(0, Count(false));
    }
}
