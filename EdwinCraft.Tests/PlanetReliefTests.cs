using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

/// <summary>Plateaus, gorges, needles and arches of a planet, on a coarse map.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class PlanetReliefTests : IClassFixture<PlanetGroundTests.Planet>, IDisposable
{
    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private PlanetRelief Relief => _atlas.Relief;
    private TerrainGenerator Generator => _session.TerrainGenerator;

    public PlanetReliefTests(PlanetGroundTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private IEnumerable<(int Point, int X, int Z)> Land => Enumerable.Range(0, _atlas.Grid.Count).Where(p => !_atlas.IsSea(p))
        .Select(p => _atlas.Grid.Block(p) is var (x, z) ? (p, x, z) : default);

    private bool IsGround(float x, float y, float z)
    {
        var density = new float[1];
        Generator.SampleDensity(density, [x], [y], [z]);
        return density[0] < 0;
    }

    // Ground at a height of 20, without the lift of the middle lands.
    private ReliefColumn Shaped(int x, int z) => Relief.At(x, z, 20) is var column ? column with { Height = column.Height - _atlas.LiftAt(x, z) } : default;

    [Fact]
    public void AGoodPartOfTheLandIsRaised_AndMostOfItIsNoCliff()
    {
        var land = Land.Where((_, i) => i % 7 == 0).Select(l => Shaped(l.X, l.Z)).ToArray();
        Assert.InRange(land.Count(l => l.Height > 35) / (float)land.Length, 0.1f, 0.5f);
        Assert.Contains(land, l => l.Height < 12);
        Assert.InRange(land.Count(l => l.Bare) / (float)land.Length, 0.005f, 0.1f);
        Assert.True(Relief.Needles.Count > 50);
        Assert.True(Relief.Arches.Count > 10);
    }

    [Fact]
    public void WaterRoadsAndSettlementsLieOnUntouchedGround()
    {
        // Rivers end in the rock of a rim.
        bool IsRim(int x, int z) => Relief.Rims.Any(r => r.Line.Closes(x, z));
        var kept = Land.Where(l => (_atlas.IsRiver(l.Point) || _atlas.IsLake(l.Point)) && !IsRim(l.X, l.Z)).Select(l => l.Point)
            .Concat(_atlas.Roads.SelectMany(r => r.Points)).Concat(_atlas.Places.Where(p => p.Kind != PlaceKind.GiantForest).Select(p => p.Point));
        foreach (int point in kept)
        {
            var (x, z) = _atlas.Grid.Block(point);
            var column = Shaped(x, z);
            Assert.True(column.Height is > 19 and < 21, $"{x} {z} {column} river {_atlas.IsRiver(point)} lake {_atlas.IsLake(point)} broad {_atlas.IsBroad(point)} depth {_atlas.WaterDepth(x, z)} place {_atlas.Places.FirstOrDefault(p => p.Point == point)}");
            Assert.False(column.Bare || column.HasArch);
        }
    }

    private float Level(Arch arch) => arch.Level + _atlas.LiftAt(arch.From.X, arch.From.Y);

    [Fact]
    public void BothEndsOfAnArchLieInRock_AndThereIsAirBelow()
    {
        int open = 0;
        foreach (var arch in Relief.Arches)
        {
            float level = Level(arch);
            foreach (var end in new[] { arch.From, arch.To }) Assert.True(IsGround(end.X, level - 2, end.Y));
            var middle = (arch.From + arch.To) / 2;
            Assert.True(IsGround(middle.X, level, middle.Y));
            if (!IsGround(middle.X, level - 12, middle.Y)) open++;
        }
        Assert.True(open > 0.8 * Relief.Arches.Count, $"{open} of {Relief.Arches.Count}");
    }

    [Fact]
    public void TheShapesGoOnAcrossTheBorder()
    {
        const int half = PlanetBuilder.DefaultPeriod / 2;
        for (int at = -half; at < half; at += 61)
        {
            Assert.Equal(Relief.At(-half, at, 20).Height, Relief.At(half, at, 20).Height, 0.05f);
            Assert.Equal(Relief.At(at, -half, 20).Height, Relief.At(at, half, 20).Height, 0.05f);
        }
    }

    [Fact]
    public void EveryLevelSeesTheSameArch()
    {
        var arch = Relief.Arches[0];
        int x0 = (int)arch.From.X & -16, y0 = (int)Level(arch) - 24 & -16, z0 = (int)arch.From.Y & -16;
        const int size = 32;
        var fine = new float[size * size * size];
        Generator.FillDensity(fine, x0, y0, z0, 1, size, size, size);
        foreach (int step in new[] { 2, 4 })
        {
            int count = size / step;
            var coarse = new float[count * count * count];
            Generator.FillDensity(coarse, x0, y0, z0, step, count, count, count);
            for (int z = 0, i = 0; z < count; z++) for (int y = 0; y < count; y++) for (int x = 0; x < count; x++, i++)
                Assert.Equal(fine[(x + (y + z * size) * size) * step], coarse[i], 0.002f);
        }
        for (int i = 0; i < fine.Length; i += 37)
        {
            var single = new float[1];
            Generator.SampleDensity(single, [x0 + i % size], [y0 + i / size % size], [z0 + i / size / size]);
            Assert.Equal(fine[i], single[0], 0.002f);
        }
    }

    [Fact]
    public void NoFarChunkHidesANeedle()
    {
        foreach (var needle in Relief.Needles.Where((_, i) => i % 9 == 0))
        {
            int top = (int)(_atlas.Height(needle.X, needle.Z) + needle.Foot + needle.Height * 0.9f);
            if (!IsGround(needle.X, top, needle.Z)) continue;
            for (byte level = 1; level <= 6; level++)
            {
                int size = 16 << level;
                var chunk = new ChunkCoord((int)MathF.Floor(needle.X / size), top / size, (int)MathF.Floor(needle.Z / size), level);
                Assert.False((level >= 4 ? Generator.GenerateSmoothChunk(chunk) : Generator.GenerateChunk(chunk)).IsUniform);
            }
        }
    }

    [Fact]
    public void NothingGrowsOnCliffs()
    {
        int plants = 0;
        var vegetation = new VegetationGenerator(Generator, TreeSpecies.LoadAll());
        foreach (var needle in Relief.Needles.Where((_, i) => i % 60 == 0))
        for (int y = 0; y < 2; y++)
            foreach (var plant in vegetation.Generate(VegetationTile.Of((int)needle.X, y * VegetationTile.Size, (int)needle.Z)))
            {
                plants++;
                Assert.False(Relief.IsBare(plant.X, plant.Z));
            }
        Assert.True(plants > 0);
    }
}
