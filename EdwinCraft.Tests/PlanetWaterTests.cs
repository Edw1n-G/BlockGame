using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

/// <summary>Rivers and lakes of a world with a planet as blocks, on a coarse map.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class PlanetWaterTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private readonly ushort _water;
    private TerrainGenerator Generator => _session.TerrainGenerator;

    public PlanetWaterTests(PlanetClimateTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Structures = false, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
        _water = _session.BlockRegistry.GetRoleBlock(BlockRoles.Water);
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private IEnumerable<int> Points => Enumerable.Range(0, _atlas.Grid.Count);
    private int[] Some(Func<int, bool> which, int count)
    {
        int[] all = [.. Points.Where(which)];
        return [.. Enumerable.Range(0, count).Select(i => all[i * all.Length / count])];
    }
    private int[] Rivers => Some(p => _atlas.IsRiver(p) && !_atlas.IsLake(p) && _atlas.LevelAt(p) > 3, 12);
    private int[] Lakes => Some(_atlas.IsLake, 8);

    [Fact]
    public void CavesAreDryDownToASeaUnderThePlanet_AndNoSeaRunsIntoThem()
    {
        long dry = 0, wet = 0;
        int[] coasts = Some(p => _atlas.IsBroad(p) != _atlas.IsBroad(_atlas.Grid.Next(p, 0)), 12);
        foreach (int point in coasts.Concat(Some(p => _atlas.IsSea(p) && _atlas.HeightAt(p) < -12, 4)))
        {
            var (px, pz) = _atlas.Grid.Block(point);
            const int bottom = -144, height = 208;
            var blocks = new ushort[16, height, 16];
            for (int cy = 0; cy < height / 16; cy++)
            {
                var chunk = Generator.GenerateChunk(ChunkData.WorldToChunkCoord(px, bottom + 16 * cy, pz));
                for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++) blocks[x, cy * 16 + y, z] = chunk.GetBlock(x, y, z);
            }
            for (int x = 1; x < 15; x++) for (int z = 1; z < 15; z++)
            {
                bool under = false;
                for (int y = height - 2; y > 0; y--)
                {
                    ushort block = blocks[x, y, z];
                    under |= block != 0 && block != _water;
                    if (!under) continue;
                    if (block == _water && bottom + y < PlanetGround.UndergroundSea) wet++;
                    if (bottom + y is >= PlanetGround.UndergroundSeaBed and < PlanetGround.UndergroundSeaBottom) Assert.True(block != 0 && block != _water);
                    if (block != 0) continue;
                    dry++;
                    Assert.True(bottom + y is >= PlanetGround.UndergroundSea or < PlanetGround.UndergroundSeaBed);
                    foreach (var (sx, sy, sz) in new[] { (x - 1, y, z), (x + 1, y, z), (x, y, z - 1), (x, y, z + 1), (x, y + 1, z) })
                        Assert.NotEqual(_water, blocks[sx, sy, sz]);
                }
            }
        }
        Assert.True(dry > 5000 && wet > 5000, $"{dry} {wet}");
    }

    [Fact]
    public void WaterStandsInItsBedAndNeverBesideOpenAir()
    {
        const int size = 48;
        int cells = 0, falls = 0;
        foreach (int point in Rivers.Concat(Lakes))
        {
            var (px, pz) = _atlas.Grid.Block(point);
            int x0 = (px & -16) - 16, z0 = (pz & -16) - 16, y0 = ((int)_atlas.LevelAt(point) & -16) - 16;
            var blocks = new ushort[size, size, size];
            for (int cx = 0; cx < 3; cx++) for (int cy = 0; cy < 3; cy++) for (int cz = 0; cz < 3; cz++)
            {
                var chunk = Generator.GenerateChunk(ChunkData.WorldToChunkCoord(x0 + cx * 16, y0 + cy * 16, z0 + cz * 16));
                for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
                    blocks[cx * 16 + x, cy * 16 + y, cz * 16 + z] = chunk.GetBlock(x, y, z);
            }
            for (int x = 1; x < size - 1; x++) for (int y = 1; y < size; y++) for (int z = 1; z < size - 1; z++)
            {
                if (blocks[x, y, z] != _water || y0 + y < TerrainGenerator.SeaLevel) continue;
                cells++;
                Assert.True(y0 + y < Generator.WaterAt(x0 + x, z0 + z));
                Assert.NotEqual(0, blocks[x, y - 1, z]);
                foreach (var (sx, sz) in new[] { (x - 1, z), (x + 1, z), (x, z - 1), (x, z + 1) })
                    if (blocks[sx, y, sz] == 0)
                    {
                        // Only where the river falls one step.
                        Assert.Equal(_water, blocks[sx, y - 1, sz]);
                        falls++;
                    }
            }
        }
        Assert.True(cells > 2000 && falls > 0, $"{cells} {falls}");
    }

    [Fact]
    public void TheCurrentCarriesDownstreamAndNeverUphill()
    {
        int moved = 0;
        foreach (int point in Rivers.Concat(Some(p => _atlas.IsLake(p) && !_atlas.IsEnd(p), 8)))
        {
            var (x, z) = _atlas.Grid.Block(point);
            var at = new Vector2(x, z);
            // The river winds around the way on the map.
            for (int i = 0; i < 400 && Generator.WaterAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y)) == PlanetWater.None; i++)
                at = new Vector2(x + i % 20 - 10, z + i / 20 - 10);
            int start = Generator.WaterAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y));
            if (start is PlanetWater.None or < 1) continue;
            var from = at;
            Assert.NotEqual(Vector2.Zero, Generator.CurrentAt(new Vector3(at.X, start - 0.5f, at.Y)));
            Assert.Equal(Vector2.Zero, Generator.CurrentAt(new Vector3(at.X, start - 60, at.Y)));
            for (int i = 0; i < 300; i++)
            {
                at += Generator.Current!.At(at.X, at.Y) * 0.1f;
                int here = Generator.WaterAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y));
                if (here != PlanetWater.None) Assert.InRange(here, 0, start);
            }
            if (Vector2.Distance(from, at) > 10) moved++;
        }
        Assert.True(moved > 8, moved.ToString());
    }

    [Fact]
    public void FarLevelsShowTheSameWater()
    {
        int seen = 0;
        foreach (int point in Lakes)
        {
            var (px, pz) = _atlas.Grid.Block(point);
            int top = Generator.WaterAt(px, pz);
            if (top < 1) continue;
            foreach (int level in new[] { 1, 2 })
            {
                int step = 1 << level;
                // The highest cell of the level whose sample lies below the surface.
                int y = (top - 1) / step * step;
                var coord = ChunkData.WorldToChunkCoord(px >> level, y >> level, pz >> level, (byte)level);
                var chunk = Generator.GenerateChunk(coord);
                int Local(int block) => (block & (16 * step - 1)) / step;
                Assert.Equal(_water, chunk.GetBlock(Local(px), Local(y), Local(pz)));
                seen++;
            }
        }
        Assert.True(seen > 6, seen.ToString());
    }

    [Fact]
    public void RiversAtTheHeightOfTheSeaAreWaterFromFarAwayToo()
    {
        int seen = 0;
        foreach (int point in Points.Where(p => _atlas.IsRiver(p) && _atlas.LevelAt(p) < 0.8f && _atlas.Discharge(p) > 300))
        {
            var (px, pz) = _atlas.Grid.Block(point);
            (px, pz) = (px & -2, pz & -2);
            if (Generator.WaterAt(px, pz) != TerrainGenerator.SeaLevel) continue;
            var chunk = Generator.GenerateChunk(ChunkData.WorldToChunkCoord(px >> 1, -1, pz >> 1, 1));
            Assert.Equal(_water, chunk.GetBlock((px & 31) / 2, 15, (pz & 31) / 2));
            seen++;
        }
        Assert.True(seen > 3, seen.ToString());
    }

    [Fact]
    public void NothingGrowsInTheWater()
    {
        var generator = new VegetationGenerator(Generator, TreeSpecies.LoadAll());
        int plants = 0;
        foreach (int point in Rivers.Concat(Lakes))
        {
            var (x, z) = _atlas.Grid.Block(point);
            foreach (var plant in generator.Generate(VegetationTile.Of(x, (int)_atlas.LevelAt(point), z)))
            {
                Assert.True(plant.Y >= Generator.WaterAt(plant.X, plant.Z), $"{plant.X} {plant.Y} {plant.Z}");
                plants++;
            }
        }
        Assert.True(plants > 50, plants.ToString());
    }

    [Fact]
    public void WaterHasNoSeamAtTheBorder()
    {
        int half = PlanetStore.MapSize / 2;
        var water = new PlanetWater(_atlas);
        for (int i = -half; i < half; i += 7)
        {
            float a = 5, b = 5, rock = 1;
            Assert.Equal(water.Shape(-half, i, ref a, ref rock), water.Shape(half, i, ref b, ref rock));
            Assert.Equal(a, b, 0.01f);
        }
    }

    [Fact]
    public void WithoutWaterTheBedsAreDry()
    {
        using var dry = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Structures = false, Water = false, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
        var (x, z) = _atlas.Grid.Block(Lakes[0]);
        Assert.Equal(PlanetWater.None, dry.TerrainGenerator.WaterAt(x, z));
        int y = (int)_atlas.LevelAt(Lakes[0]) - 1;
        Assert.NotEqual(_water, dry.TerrainGenerator.GenerateChunk(ChunkData.WorldToChunkCoord(x, y, z)).GetBlock(x & 15, y & 15, z & 15));
        Assert.Equal(Vector2.Zero, dry.TerrainGenerator.CurrentAt(new Vector3(x, _atlas.LevelAt(Lakes[0]), z)));
    }
}
