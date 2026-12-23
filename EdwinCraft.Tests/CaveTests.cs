using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Tests;

public class CaveTests
{
    [Fact]
    public void CavesOnlyRemoveUndergroundBlocksBelowTheLimit()
    {
        using var caves = new EngineSession(new GameSettings { Seed = 1 });
        using var solid = new EngineSession(new GameSettings { Seed = 1, Caves = false });
        var registry = caves.BlockRegistry;
        ushort stone = registry.GetBlockId("core:stone"), dirt = registry.GetBlockId("core:dirt"), water = registry.FluidId;
        ushort lava = registry.GetRoleBlock(BlockRoles.Lava);
        int carved = 0, lavaCells = 0;
        for (int cx = -3; cx <= 3; cx++) for (int cy = -4; cy <= 4; cy++) for (int cz = -3; cz <= 3; cz++)
        {
            var coord = new ChunkCoord(cx, cy, cz, 0);
            var a = caves.TerrainGenerator.GenerateChunk(coord);
            var b = solid.TerrainGenerator.GenerateChunk(coord);
            for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            {
                ushort with = a.GetBlock(x, y, z), without = b.GetBlock(x, y, z);
                if (with == without) continue;
                carved++;
                Assert.True(without == stone || without == dirt || registry.HasTag(without, "tag:ore") || registry.HasTag(without, "tag:earth") || without == registry.GetBlockId("core:mud"), $"carved a {registry.GetBlockName(without)} block");
                int worldY = cy * 16 + y;
                Assert.True(worldY < CaveCarver.MaxY);
                Assert.Equal(worldY < TerrainGenerator.LavaLevel ? lava : worldY < TerrainGenerator.SeaLevel ? water : (ushort)0, with);
                if (with == lava) lavaCells++;
            }
        }
        Assert.True(carved > 500, $"only {carved} blocks carved");
        Assert.True(lavaCells > 0, "no lava in the deep caves");
    }

    [Fact]
    public void LavaIsOnForNewWorldsOffForBenchmarksAndOffForOldWorldFiles()
    {
        Assert.True(new GameSettings().Lava);
        Assert.False(new GameSettings { Lava = false }.Clone().Lava);
        Assert.False(EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().Lava);
        Assert.False(EdwinCraft.Benchmarks.Workloads.WorkloadCatalog.Settings().Lava);
        var settings = new GameSettings();
        new EdwinCraft.Core.Terrain.Persistence.WorldManifest { Seed = 1 }.ApplyTo(settings);
        Assert.False(settings.Lava);
        EdwinCraft.Core.Terrain.Persistence.WorldManifest.From(new GameSettings()).ApplyTo(settings);
        Assert.True(settings.Lava);
    }

    [Fact]
    public void WithoutLavaDeepCavesHoldWater()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Lava = false });
        ushort lava = session.BlockRegistry.GetRoleBlock(BlockRoles.Lava);
        for (int cx = -2; cx <= 2; cx++) for (int cz = -2; cz <= 2; cz++)
            Assert.DoesNotContain(lava, session.TerrainGenerator.GenerateChunk(new ChunkCoord(cx, -4, cz, 0)).Blocks ?? []);
    }

    [Fact]
    public void CaveMaskIsAPureFunctionOfSeedAndPosition()
    {
        var first = new bool[4096];
        var second = new bool[4096];
        Assert.True(CaveCarver.Fill(first, 7, 32, -16, 48, 1));
        Assert.True(CaveCarver.Fill(second, 7, 32, -16, 48, 1));
        Assert.Equal(first, second);
        Assert.False(CaveCarver.Fill(second, 7, 0, CaveCarver.MaxY, 0, 1));
        Assert.InRange(CaveCarver.ValueNoise(7, 1.7f, -0.3f, 2.2f), 0f, 1f);
    }

    [Fact]
    public void CavesAreOnByDefaultClonedAndOffForBenchmarks()
    {
        Assert.True(new GameSettings().Caves);
        Assert.False(new GameSettings { Caves = false }.Clone().Caves);
        Assert.False(EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().Caves);
        Assert.False(EdwinCraft.Benchmarks.Workloads.WorkloadCatalog.Settings().Caves);
    }

    [Fact]
    public void OreVeinsOnlyReplaceStoneWithinTheirHeightsAndRepeatForTheSameSeed()
    {
        using var ores = new EngineSession(new GameSettings { Seed = 3, Caves = false });
        using var plain = new EngineSession(new GameSettings { Seed = 3, Caves = false, Ores = false });
        var registry = ores.BlockRegistry;
        ushort stone = registry.GetBlockId("core:stone");
        var veins = registry.Ores.ToDictionary(o => o.BlockId);
        Assert.Contains(registry.GetBlockId("core:coal_ore"), veins.Keys);
        Assert.Contains(registry.GetBlockId("core:iron_ore"), veins.Keys);
        var counts = new Dictionary<ushort, int>();
        for (int cx = -2; cx <= 2; cx++) for (int cy = -6; cy <= 3; cy++) for (int cz = -2; cz <= 2; cz++)
        {
            var coord = new ChunkCoord(cx, cy, cz, 0);
            var a = ores.TerrainGenerator.GenerateChunk(coord);
            var b = plain.TerrainGenerator.GenerateChunk(coord);
            Assert.Equal(a.Blocks ?? [], ores.TerrainGenerator.GenerateChunk(coord).Blocks ?? []);
            for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            {
                ushort with = a.GetBlock(x, y, z), without = b.GetBlock(x, y, z);
                if (with == without) continue;
                Assert.Equal(stone, without);
                Assert.True(veins.TryGetValue(with, out var vein), $"{registry.GetBlockName(with)} is not an ore");
                Assert.InRange(cy * 16 + y, vein.MinY, vein.MaxY);
                counts[with] = counts.GetValueOrDefault(with) + 1;
            }
        }
        // Both ores show up in a few hundred chunks of underground.
        Assert.True(counts.GetValueOrDefault(registry.GetBlockId("core:coal_ore")) > 100, "too little coal");
        Assert.True(counts.GetValueOrDefault(registry.GetBlockId("core:iron_ore")) > 30, "too little iron");
        // Diamonds are a find: there are some, but far fewer than iron.
        int diamonds = counts.GetValueOrDefault(registry.GetBlockId("core:diamond_ore"));
        Assert.InRange(diamonds, 5, counts[registry.GetBlockId("core:iron_ore")] / 3);
    }

    // Chunks nobody built in are generated again on every start, so a saved world's ore must not move when blocks are
    // added. These are the seeds the first worlds with ore were made with.
    [Fact]
    public void OreVeinsStayWhereTheyWereWhenBlocksAreAdded()
    {
        using var session = new EngineSession(new GameSettings { Seed = 3 });
        var seeds = session.BlockRegistry.Ores.ToDictionary(o => session.BlockRegistry.GetBlockName(o.BlockId)!, o => o.Seed);
        Assert.Equal(7, seeds["core:coal_ore"]);
        Assert.Equal(16, seeds["core:iron_ore"]);
    }

    [Fact]
    public void OresAreOnForNewWorldsOffForBenchmarksAndOffForOldWorldFiles()
    {
        Assert.True(new GameSettings().Ores);
        Assert.False(new GameSettings { Ores = false }.Clone().Ores);
        Assert.False(EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().Ores);
        Assert.False(EdwinCraft.Benchmarks.Workloads.WorkloadCatalog.Settings().Ores);
        // A world.json from before ores has no "Ores" field: that world keeps generating without them.
        var settings = new GameSettings();
        new EdwinCraft.Core.Terrain.Persistence.WorldManifest { Seed = 1 }.ApplyTo(settings);
        Assert.False(settings.Ores);
        EdwinCraft.Core.Terrain.Persistence.WorldManifest.From(new GameSettings()).ApplyTo(settings);
        Assert.True(settings.Ores);
    }
}
