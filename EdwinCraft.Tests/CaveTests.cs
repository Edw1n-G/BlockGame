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
        int carved = 0;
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
                Assert.True(without == stone || without == dirt, $"carved a {registry.GetBlockName(without)} block");
                int worldY = cy * 16 + y;
                Assert.True(worldY < CaveCarver.MaxY);
                Assert.Equal(worldY < TerrainGenerator.SeaLevel ? water : (ushort)0, with);
            }
        }
        Assert.True(carved > 500, $"only {carved} blocks carved");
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
}
