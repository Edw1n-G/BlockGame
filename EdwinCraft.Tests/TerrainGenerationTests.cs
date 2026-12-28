using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Tests;

public class TerrainGenerationTests
{
    private static EngineSession NewSession(int seed, int mapSize = 100)
        => new(new GameSettings { Seed = seed, MapSize = mapSize });

    private static IEnumerable<ChunkCoord> SampleCoords()
    {
        for (int x = -2; x <= 2; x++)
        for (int y = -1; y <= 3; y++)
        for (int z = -2; z <= 2; z++)
        {
            yield return new ChunkCoord(x, y, z, 0);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(12345)]
    public void SameSeed_ProducesIdenticalChunks_AcrossSessions(int seed)
    {
        using var a = NewSession(seed);
        using var b = NewSession(seed);

        foreach (ChunkCoord coord in SampleCoords())
        {
            ChunkData chunkA = a.TerrainGenerator.GenerateChunk(coord);
            ChunkData chunkB = b.TerrainGenerator.GenerateChunk(coord);

            Assert.Equal(chunkA.Blocks, chunkB.Blocks);
        }
    }

    [Fact]
    public void ChunksRecognizedAsAirHoldNoGround()
    {
        using var session = NewSession(1, mapSize: 500);
        var random = new Random(3);
        var field = new float[16 * 17 * 16];
        int air = 0, recognized = 0;
        for (int i = 0; i < 600; i++)
        {
            int x = random.Next(-400, 400) * 16, y = random.Next(0, 36) * 16, z = random.Next(-400, 400) * 16;
            session.TerrainGenerator.FillDensity(field, x, y, z, 1);
            bool solid = Core.Terrain.Generation.TerrainGenerator.HasSolidVoxel(field);
            if (!solid) air++;
            if (!session.TerrainGenerator.IsSurelyAir(x, y, z, 16)) continue;
            recognized++;
            Assert.False(solid);
        }
        Assert.InRange(recognized, air / 2, air);
    }

    [Fact]
    public void ChildrenAFarChunkKnowsToBePlainComeOutTheSameWithoutNoise()
    {
        using var session = NewSession(1, mapSize: 500);
        var terrain = session.TerrainGenerator;
        var random = new Random(5);
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        int air = 0, rock = 0;
        for (int i = 0; i < 200; i++)
        {
            int level = 2 + i % 4, size = 16 << level;
            var parent = new ChunkCoord(random.Next(-4000, 4000) / size, random.Next(-500, 500) / size, random.Next(-4000, 4000) / size, (byte)level);
            // The coarsest child level that is blocky here is made from a smooth parent.
            var plain = (level >= 4 ? terrain.GenerateSmoothChunk(parent) : terrain.GenerateChunk(parent)).PlainOctants;
            LodTree.Children(parent, children);
            foreach (var child in children)
            {
                if (plain.Of(child) is not { } solid) continue;
                if (solid) rock++; else air++;
                if (level > 4)
                    Assert.Equal(terrain.GenerateSmoothChunk(child).SmoothTriangles, terrain.GenerateSmoothChunk(child, null, solid).SmoothTriangles);
                else
                {
                    // Pockets of dirt deep in the rock may be missing: nobody sees them, as these chunks cannot be dug in.
                    var blocks = terrain.GenerateChunk(child).Blocks;
                    Assert.Equal(blocks?.Select(b => b != 0), terrain.GenerateChunk(child, null, solid).Blocks?.Select(b => b != 0));
                }
            }
        }
        Assert.True(air > 100 && rock > 100, $"{air} of air and {rock} of rock recognized");
    }

    [Fact]
    public void GeneratingTheSameChunkTwice_IsRepeatable()
    {
        using var session = NewSession(7);
        var coord = new ChunkCoord(1, 0, -1, 0);

        ChunkData first = session.TerrainGenerator.GenerateChunk(coord);
        ushort[] saved = (ushort[])first.Blocks!.Clone();
        // Reuse temporary generation buffers for different chunks and LODs.
        for (byte lod = 0; lod < 4; lod++)
            session.TerrainGenerator.GenerateChunk(new ChunkCoord(-2, -58, 3, lod));
        ChunkData second = session.TerrainGenerator.GenerateChunk(coord);

        Assert.Equal(saved, first.Blocks);
        Assert.Equal(first.Blocks, second.Blocks);
        Assert.Equal(coord, first.Coord);
    }

    [Fact]
    public void DifferentSeeds_ProduceDifferentTerrain()
    {
        using var a = NewSession(1);
        using var b = NewSession(2);

        bool anyDifference = SampleCoords().Any(coord =>
            !a.TerrainGenerator.GenerateChunk(coord).Blocks!
                .AsSpan()
                .SequenceEqual(b.TerrainGenerator.GenerateChunk(coord).Blocks!));

        Assert.True(anyDifference, "Seeds 1 and 2 generated identical terrain in every sampled chunk.");
    }

    [Fact]
    public void GeneratedBlocks_AreAllRegisteredTerrainBlocks()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld });
        var registry = session.BlockRegistry;
        var allowed = new HashSet<ushort>
        {
            0,
            registry.GetBlockId("core:dirt"),
            registry.GetBlockId("core:grass"),
            registry.GetBlockId("core:stone"),
            registry.GetBlockId("core:snow"),
            registry.GetBlockId("core:sand"),
            registry.GetBlockId("core:thorny_cactus"),
            registry.GetBlockId("core:tree_log"),
            registry.GetBlockId("core:tree_leaves"),
            registry.GetBlockId("core:water"),
            registry.GetBlockId("core:coal_ore"),
            registry.GetBlockId("core:iron_ore"),
            registry.GetBlockId("core:diamond_ore"),
        };
        foreach (var surface in EdwinCraft.Core.Terrain.Generation.BiomeSurface.Resolve(EdwinCraft.Core.Terrain.Generation.BiomeSurfaceDefinition.Shipped, registry))
            if (surface is not null) allowed.UnionWith(surface.Layers.Append(surface.Top).Append(surface.Patch).Append(surface.Under));

        foreach (ChunkCoord coord in SampleCoords())
        {
            ChunkData chunk = session.TerrainGenerator.GenerateChunk(coord);

            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
            for (int z = 0; z < 16; z++)
                Assert.Contains(chunk.GetBlock(x, y, z), allowed);
        }
    }

    [Theory]
    [InlineData(11, 0, 0)]
    [InlineData(-11, 0, 0)]
    [InlineData(0, 0, 11)]
    [InlineData(0, 0, -11)]
    public void ChunksOutsideTheMap_AreAir_ButStillExist(int x, int y, int z)
    {
        using var session = NewSession(1, mapSize: 10);
        var coord = new ChunkCoord(x, y, z, 0);

        ChunkData chunk = session.TerrainGenerator.GenerateChunk(coord);

        Assert.Equal(coord, chunk.Coord);
        Assert.True(chunk.IsEmpty());
    }

    [Fact]
    public void Generator_UsesTheSettingsOfItsOwnSession()
    {
        using var small = NewSession(1, mapSize: 10);
        using var large = NewSession(1, mapSize: 100);
        var coord = new ChunkCoord(20, 0, 0, 0); // outside the small map, inside the large one

        Assert.True(small.TerrainGenerator.GenerateChunk(coord).IsEmpty());
        Assert.NotNull(large.TerrainGenerator.GenerateChunk(coord).Blocks);
    }

    [Fact]
    [Trait("Category", "Threaded")]
    public async Task ConcurrentGenerationKeepsTemporaryBuffersIndependent()
    {
        using var session = NewSession(1);
        ChunkCoord[] coords = [new(0, -58, 0, 0), new(-1, -29, 2, 1),
            new(2, -15, -1, 2), new(0, 64, 0, 0)];
        var expected = coords.Select(c => session.TerrainGenerator.GenerateChunk(c).Blocks).ToArray();
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, coords.Length).Select(i => Task.Run(() =>
        {
            start.Wait();
            for (int round = 0; round < 20; round++)
                Assert.Equal(expected[i], session.TerrainGenerator.GenerateChunk(coords[i]).Blocks);
        })).ToArray();
        start.Set();
        await Task.WhenAll(tasks);
    }

    [Fact]
    public void AFarChunkKeepsItsBlocksWhenTheSameThreadMakesTheNextOne()
    {
        using var session = new EngineSession(new GameSettings());
        var first = session.TerrainGenerator.GenerateChunk(new ChunkCoord(0, 0, 0, 1));
        var blocks = (ushort[])first.Blocks!.Clone();
        for (int y = -3; y <= 3; y++) session.TerrainGenerator.GenerateChunk(new ChunkCoord(5, y, 5, 1));
        Assert.Equal(blocks, first.Blocks);
    }
}
