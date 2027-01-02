using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Planet.Deep;

namespace EdwinCraft.Tests;

/// <summary>The ground of a world with a planet, on a coarse map.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class PlanetGroundTests : IClassFixture<PlanetGroundTests.Planet>, IDisposable
{
    private const int Half = PlanetBuilder.DefaultPeriod / 2, Seed = 7;

    public sealed class Planet
    {
        public readonly PlanetAtlas Atlas = new PlanetBuilder(Seed, 256).Build();
    }

    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private TerrainGenerator Generator => _session.TerrainGenerator;

    public PlanetGroundTests(Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private IEnumerable<int> Points => Enumerable.Range(0, _atlas.Grid.Count);
    // Steep in the middle and all around, but not a pit or peak, which the ground between the points of the map rounds off.
    // Kept, because the ground itself moves with the graph.
    private int[] SteepPlaces => _steep ??= Points.Where(p => _atlas.HeightAt(p) > 40).OrderByDescending(p => Enumerable.Range(0, 8).Min(d => _atlas.SlopeAt(_atlas.Grid.Next(p, d))))
        .Where(p => _atlas.Grid.Block(p) is var (x, z) && MathF.Abs(Generator.GroundAt(x, z) - _atlas.HeightAt(p)) < 12).Take(6).ToArray();
    private int[]? _steep;
    private int Steep => SteepPlaces[0];
    private int Flat => Points.First(p => !_atlas.IsSea(p) && _atlas.HeightAt(p) > 20 && _atlas.SlopeAt(p) < 0.05f);

    private float[] Cube(int point, int step = 1, int size = 32, int shift = 0)
    {
        var (x, z) = _atlas.Grid.Block(point);
        int y = (int)_atlas.HeightAt(point);
        var field = new float[size * size * size];
        Generator.FillDensity(field, (x & -16) + shift, (y & -16) - 16 + shift, (z & -16) + shift, step, size, size, size);
        return field;
    }

    [Fact]
    public void TheGroundFollowsTheMap()
    {
        foreach (int point in Points.Where(p => p % 311 == 0 && _atlas.SlopeAt(p) < 0.1f))
        {
            var (x, z) = _atlas.Grid.Block(point);
            if (_atlas.Relief.IsRim(x, z)) continue;
            // In front of a gate a heap of earth leads down, and on a map this coarse the water of the middle lands reaches that far, too.
            if (_atlas.Relief.Rims.Any(rim => MathF.Abs(rim.Line.Across(x, z)) < 300)) continue;
            if (_atlas.IsSea(point) && _atlas.HeightAt(point) < -3) Assert.Equal(TerrainGenerator.SeaLevel, Generator.GroundAt(x, z));
            else if (_atlas.HeightAt(point) > 10 && !_atlas.IsLake(point) && !Generator.IsCliff(x, z))
            {
                float shaped = _atlas.Relief.At(x, z, _atlas.UnliftedAt(point)).Height;
                Assert.InRange(Generator.GroundAt(x, z), shaped - 9, shaped + 9);
            }
        }
    }

    // The height of the ground with the half block on it, over a square of columns; null where it is no plain ground.
    private float?[,] Walked(int startX, int startZ, int size, out int halves)
    {
        var registry = _session.BlockRegistry;
        var chunks = new Dictionary<(int, int, int), ushort[]?>();
        ushort At(int x, int y, int z)
        {
            var key = (x >> 4, y >> 4, z >> 4);
            if (!chunks.TryGetValue(key, out var blocks)) chunks[key] = blocks = Generator.GenerateChunk(new ChunkCoord(key.Item1, key.Item2, key.Item3, 0)).Blocks;
            return blocks?[ChunkData.ToIndex(x & 15, y & 15, z & 15)] ?? 0;
        }
        var heights = new float?[size, size];
        halves = 0;
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            int ground = Generator.GroundAt(startX + x, startZ + z);
            ushort above = At(startX + x, ground + 1, startZ + z);
            if (above == 0) heights[x, z] = ground + 1;
            else if (registry.SlabOf(above) is { } slab && slab.Bottom == above)
            {
                Assert.Equal(slab.Full, At(startX + x, ground, startZ + z));
                heights[x, z] = ground + 1.5f;
                halves++;
            }
        }
        return heights;
    }

    // No rim and no cliff of a plateau, gorge or needle around; those have steps of any height.
    private bool IsPlain(int point)
    {
        var (x, z) = _atlas.Grid.Block(point);
        for (int dx = -32; dx <= 48; dx += 4)
        for (int dz = -32; dz <= 48; dz += 4)
            if (Generator.IsCliff(x + dx, z + dz) || _atlas.Relief.IsRim(x + dx, z + dz)
                // Nor water, which has banks.
                || Generator.WaterAt(x + dx, z + dz) != PlanetWater.None
                // Nor a ramp up to a plateau.
                || Math.Abs(Generator.GroundAt(x + dx, z + dz) - Generator.GroundAt(x + dx + 8, z + dz)) > 3 || Math.Abs(Generator.GroundAt(x + dx, z + dz) - Generator.GroundAt(x + dx, z + dz + 8)) > 3) return false;
        return true;
    }

    [Fact]
    public void GentleLandGoesUpInHalfBlocks()
    {
        const int size = 48; // Over the edges of chunks too.
        int climbed = 0;
        foreach (int point in Points.Where(p => _atlas.HeightAt(p) > 12 && _atlas.SlopeAt(p) is > 0.08f and < 0.2f && !_atlas.IsRiver(p) && !_atlas.IsLake(p) && IsPlain(p)).Where((_, i) => i % 97 == 0).Take(5))
        {
            var (x, z) = _atlas.Grid.Block(point);
            var heights = Walked((x & -16) - 16, (z & -16) - 16, size, out int halves);
            // Only beside the steps.
            Assert.InRange(halves, 1, size * size / 2);
            int full = 0, steps = 0;
            for (int i = 1; i < size; i++)
            for (int j = 1; j < size; j++)
                foreach (float? before in new[] { heights[i - 1, j], heights[i, j - 1] })
                    if (before is { } from && heights[i, j] is { } to && from != to)
                    {
                        steps++;
                        if (MathF.Abs(from - to) > 0.5f) full++;
                    }
            Assert.True(full <= steps / 15, $"{x} {z}: {full} of {steps}, rims {string.Join(' ', _atlas.Relief.Rims.Select(r => r.Line.Across(x, z)))}");
            climbed += steps;
        }
        Assert.True(climbed > 500);
    }

    [Fact]
    public void ARimIsHardRockAllTheWayDown()
    {
        ushort hard = _session.BlockRegistry.RequireRoleBlock(BlockRoles.HardRock), stone = _session.BlockRegistry.RequireRoleBlock(BlockRoles.Stone);
        foreach (var rim in _atlas.Relief.Rims)
            for (int d = 0; d < 16; d++)
            {
                float angle = d * MathF.Tau / 16;
                var at = rim.Line.Middle + rim.Line.Radius(angle, out _) * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                int x = WorldWrap.Block((int)at.X), z = WorldWrap.Block((int)at.Y);
                if (!_atlas.Relief.IsRim(x, z) || _atlas.Relief.At(x, z, _atlas.Unlifted(x, z)).HasArch) continue;
                int top = Generator.GroundAt(x, z);
                // Also where caves, ores and far chunks would come.
                for (int y = top - 8; y > -120; y -= 16)
                    Assert.True(hard == Generator.GenerateChunk(ChunkData.WorldToChunkCoord(x, y, z)).GetBlock(x & 15, y & 15, z & 15), $"{x} {y} {z} top {top} {_atlas.Relief.At(x, z, _atlas.Unlifted(x, z))}");
                var chunk = Generator.GenerateChunk(ChunkData.WorldToChunkCoord(x, top - 20, z));
                Assert.DoesNotContain(stone, Enumerable.Range(0, 16).Where(i => _atlas.Relief.IsRim((x & -16) + i, z)).Select(i => chunk.GetBlock(i, top - 20 & 15, z & 15)));
            }
    }

    [Fact]
    public void HalfStepsOnRockAskForNoJump()
    {
        const int size = 48;
        int tooHigh = 0, laid = 0;
        // A single place may be a stair of ledges, so several count together.
        foreach (int point in SteepPlaces)
        {
            var (x, z) = _atlas.Grid.Block(point);
            var heights = Walked((x & -16) - 16, (z & -16) - 16, size, out int halves);
            laid += halves;
            // Nobody walks up more than one block at once.
            for (int i = 1; i < size; i++)
            for (int j = 1; j < size; j++)
                foreach (float? before in new[] { heights[i - 1, j], heights[i, j - 1] })
                    if (MathF.Abs((heights[i, j] - before) ?? 0) == 1.5f) tooHigh++;
        }
        Assert.True(laid > 0);
        Assert.InRange(tooHigh, 0, laid / 3);
    }

    [Fact]
    public void EveryLevelAndEveryQuestionGetTheSameGround()
    {
        var (px, pz) = _atlas.Grid.Block(Steep);
        const int size = 24;
        // Not a multiple of the graph's spacing, as in chunks with a border.
        int x0 = (px & -16) - 2, y0 = ((int)_atlas.HeightAt(Steep) & -16) - 18, z0 = (pz & -16) - 2;
        var fine = new float[size * size * size];
        Generator.FillDensity(fine, x0, y0, z0, 1, size, size, size);
        foreach (int step in new[] { 2, 4 })
        {
            int first = step == 4 ? 2 : 0, count = (size - first) / step;
            var coarse = new float[count * count * count];
            Generator.FillDensity(coarse, x0 + first, y0 + first, z0 + first, step, count, count, count);
            for (int z = 0, i = 0; z < count; z++) for (int y = 0; y < count; y++) for (int x = 0; x < count; x++, i++)
                Assert.Equal(fine[first + x * step + ((first + y * step) + (first + z * step) * size) * size], coarse[i], 0.002f);
        }
        var (sx, sy, sz) = (new float[fine.Length], new float[fine.Length], new float[fine.Length]);
        for (int i = 0; i < fine.Length; i++) (sx[i], sy[i], sz[i]) = (x0 + i % size, y0 + i / size % size, z0 + i / size / size);
        var single = new float[fine.Length];
        Generator.SampleDensity(single, sx, sy, sz);
        for (int i = 0; i < fine.Length; i++) Assert.Equal(fine[i], single[i], 0.002f);
    }

    [Fact]
    public void ThereIsNoSeamAtTheBorder()
    {
        int highest = Enumerable.Range(0, _atlas.Grid.Size).Select(row => _atlas.Grid.At(0, row)).MaxBy(p => _atlas.SlopeAt(p));
        int y = (int)_atlas.HeightAt(highest) & -16, z = _atlas.Grid.Block(highest).Z & -16;
        float[] beyond = new float[16 * 17 * 16], otherSide = new float[16 * 17 * 16];
        Generator.FillDensity(beyond, Half, y, z, 1);
        Generator.FillDensity(otherSide, -Half, y, z, 1);
        for (int i = 0; i < beyond.Length; i++) Assert.Equal(otherSide[i], beyond[i], 0.002f);
    }

    [Fact]
    public void SteepRockHangsOver_AndFlatLandDoesNot()
    {
        Assert.True(SteepPlaces.Sum(p => Undersides(Cube(p, size: 64))) > 120);
        Assert.Equal(0, Undersides(Cube(Flat, size: 64)));

        static int Undersides(float[] field) =>
            Enumerable.Range(0, field.Length).Count(i => i / 64 % 64 > 0 && field[i] < 0 && field[i - 64] >= 0);
    }

    [Fact]
    public void ALiveGraphChangesSteepRockAlone()
    {
        float[] steep = Cube(Steep), flat = Cube(Flat);
        // One that makes whole worlds, with values of any size: the ground stays where the map has it.
        Assert.True(_session.Context.NoiseCalculator.TrySetNodeTree(GameSettings.DefaultWorldtype));
        Assert.Equal(flat, Cube(Flat));
        var changed = Cube(Steep);
        Assert.NotEqual(steep, changed);
        for (int i = 0; i < steep.Length; i++) Assert.InRange(MathF.Abs(steep[i] - changed[i]), 0, 2 * 1.25f * PlanetGround.RockStrength + 0.01f);
    }

    [Fact]
    public void ThePlanetsGraphGoesFromMinusOneToOne()
    {
        using var noise = new NoiseCalculator(GameSettings.PlanetWorldtype, Seed);
        var values = noise.GetNoiseValues(0, 0, 0, 64, 64, 64, 4);
        Assert.InRange(values.Min(), -1.6f, -0.8f);
        Assert.InRange(values.Max(), 0.8f, 1.6f);
    }

    [Fact]
    public void AChunkCalledAirHoldsNoGround()
    {
        int air = 0;
        var (px, pz) = _atlas.Grid.Block(Steep);
        var field = new float[16 * 17 * 16];
        for (int cx = -2; cx <= 2; cx++) for (int cz = -2; cz <= 2; cz++) for (int cy = -4; cy <= 6; cy++)
        {
            int x = (px & -16) + cx * 16, y = ((int)_atlas.HeightAt(Steep) & -16) + cy * 16, z = (pz & -16) + cz * 16;
            if (!Generator.IsSurelyAir(x, y, z, 16)) continue;
            air++;
            Generator.FillDensity(field, x, y, z, 1);
            Assert.False(TerrainGenerator.HasSolidVoxel(field));
        }
        Assert.True(air > 0);
    }

    [Fact]
    public void PlayersStartOnDryGround()
    {
        var (x, y, z) = Generator.StartOn(_atlas);
        Assert.True(y > TerrainGenerator.SeaLevel + TerrainGenerator.BeachHeight);
        Assert.True(_atlas.Grid.Distance(_atlas.Grid.PointAt(x, z), _atlas.Start!.Value) <= 12 * 1.5f * _atlas.Grid.Spacing);
        float[] density = new float[2];
        Generator.SampleDensity(density, [x, x], [y, y + 1], [z, z]);
        Assert.True(density[0] < 0 && density[1] >= 0);
    }

    [Fact]
    public void TheMantleIsWhole_AndNobodyDigsIntoIt()
    {
        // Caves reach any depth in a world without a planet.
        for (int cx = 0; cx < 6; cx++) for (int cz = 0; cz < 6; cz++)
            Assert.DoesNotContain((ushort)0, Blocks(new ChunkCoord(cx, PlanetGround.Mantle / 16 - 1, cz, 0)));

        // Nobody digs below the deep world, which is the lowest that there is.
        const int lowest = DeepMap.Bottom;
        foreach (int y in new[] { lowest >> 4, (lowest >> 4) - 1 })
        {
            var stone = new ushort[ChunkData.BlockCount];
            Array.Fill(stone, _session.BlockRegistry.GetBlockId("core:stone"));
            _session.ChunkProvider.Chunkdata[new ChunkCoord(0, y, 0, 0)] = new ChunkData(new ChunkCoord(0, y, 0, 0), stone);
        }
        Assert.NotEqual(0, _session.Rules.Break(3, lowest, 3));
        Assert.Equal(0, _session.Rules.Break(3, lowest - 1, 3));
        Assert.NotEqual(0, _session.World.GetBlockAt(3, lowest - 1, 3));

        // Without lava and water, so a cave would show.
        ushort[] Blocks(ChunkCoord at)
        {
            using var dry = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
                settings: new GameSettings { Seed = Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype, Water = false, Lava = false, Ores = false }, planet: _atlas));
            var data = dry.TerrainGenerator.GenerateChunk(at);
            return [.. Enumerable.Range(0, ChunkData.BlockCount).Select(i => data.GetBlock(i >> 8, i >> 4 & 15, i & 15))];
        }
    }

    [Fact]
    public void AWorldWithoutAPlanetHasNoLimits()
    {
        using var session = new EngineSession(new GameSettings { Seed = Seed });
        Assert.True(session.Rules.CanBreak(-5000));
        Assert.Equal((2, 192), session.TerrainGenerator.GroundSpan(0, 0));
    }
}
