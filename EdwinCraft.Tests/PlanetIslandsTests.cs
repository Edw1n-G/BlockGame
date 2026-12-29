using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Tests;

/// <summary>Floating islands and the halls below them, on a coarse map.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class PlanetIslandsTests : IClassFixture<PlanetGroundTests.Planet>, IDisposable
{
    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private TerrainGenerator Generator => _session.TerrainGenerator;
    private PlanetIslands Islands => _atlas.Islands;

    public PlanetIslandsTests(PlanetGroundTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = 7, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private IEnumerable<(int X, int Z, float Low, float High)> Columns(Island island, int step = 4)
    {
        for (int x = -(int)island.Reach; x <= island.Reach; x += step)
        for (int z = -(int)island.Reach; z <= island.Reach; z += step)
        {
            int px = (int)Islands.Canonical(island.X + x), pz = (int)Islands.Canonical(island.Z + z);
            var (low, high) = Islands.At(px, pz);
            if (low < high) yield return (px, pz, low, high);
        }
    }

    [Fact]
    public void TheyFloatOverHighGroundWithAirBelow()
    {
        Assert.NotEmpty(Islands.Middles);
        Assert.Equal(_atlas.Places.Count(p => p.Kind == PlaceKind.FloatingIslands), Islands.Middles.Count);
        Assert.True(Islands.All.Count >= 4 * Islands.Middles.Count);
        foreach (var island in Islands.All)
        {
            var columns = Columns(island).ToArray();
            Assert.NotEmpty(columns);
            Assert.All(columns, c => Assert.True(c.Low > _atlas.Height(c.X, c.Z) + 8, $"{c} touches the ground"));
            Assert.All(columns, c => Assert.True(c.High < PlanetGround.Ceiling - 60));
        }
    }

    [Fact]
    public void BlocksFollowTheIslandAndNobodyBuildsOnIt()
    {
        var island = Islands.Middles[0];
        var (x, z, low, high) = Columns(island).MaxBy(c => c.High - c.Low);
        float[] y = [low - 6, low + 3, (low + high) / 2, high - 2, high + 4], density = new float[y.Length];
        Generator.SampleDensity(density, Enumerable.Repeat((float)x, y.Length).ToArray(), y, Enumerable.Repeat((float)z, y.Length).ToArray());
        Assert.Equal([false, true, true, true, false], density.Select(TerrainGenerator.IsSolid));
        Assert.True(Generator.GroundAt(x, z) < low);

        var top = Generator.GenerateChunk(new ChunkCoord(x >> 4, (int)high - 1 >> 4, z >> 4, 0));
        Assert.True(_session.BlockRegistry.IsSolid(top.GetBlock(x & 15, (int)high - 1 & 15, z & 15)));
    }

    [Fact]
    public void CrystalShowsOnTheLowerSide()
    {
        ushort crystal = _session.BlockRegistry.GetRoleBlock(BlockRoles.SkyCrystal);
        Assert.NotEqual(0, crystal);
        var columns = Columns(Islands.Middles[0]).Where(c => c.High - c.Low > 12).ToArray();
        var with = columns.Where(c => Islands.CrystalAt(c.X, c.Z) > 1).ToArray();
        Assert.InRange(with.Length, columns.Length / 20, columns.Length / 2);
        foreach (var (x, z, low, _) in with.Take(10))
        {
            int y = (int)MathF.Ceiling(low);
            Assert.Equal(crystal, Generator.GenerateChunk(new ChunkCoord(x >> 4, y >> 4, z >> 4, 0)).GetBlock(x & 15, y & 15, z & 15));
        }
    }

    [Fact]
    public void FarLevelsNeverOverlookOne()
    {
        // The smallest, seen in the coarsest level.
        var island = Islands.All.MinBy(i => i.Radius);
        const int lod = 8, length = 16 << lod;
        static int At(float block) => (int)MathF.Floor(block / length);
        var chunk = Generator.GenerateChunk(new ChunkCoord(At(island.X), At(island.Top), At(island.Z), lod));
        Assert.False(chunk.IsUniform);
    }

    [Fact]
    public void EveryGroupHasAHallThatCanBeReached()
    {
        var halls = Generator.Caverns!.Halls.ToArray();
        Assert.True(halls.Length >= Islands.Middles.Count - 1, $"{halls.Length} of {Islands.Middles.Count}");
        foreach (var hall in halls)
        {
            Assert.True(hall.Min.Y > PlanetGround.Mantle);
            Assert.True(hall.Mouth.Y > TerrainGenerator.SeaLevel);
            for (int i = 1; i < hall.Way.Length; i++)
                Assert.InRange((hall.Way[i] - hall.Way[i - 1]).Length(), 0.5f, 2.5f);
        }
        // The rooms and the way are open and dry.
        var one = halls[0];
        foreach (var p in one.Way.Where((_, i) => i % 25 == 0).Append(one.Way[^1]))
        {
            int x = (int)Islands.Canonical(MathF.Floor(p.X)), y = (int)MathF.Floor(p.Y), z = (int)Islands.Canonical(MathF.Floor(p.Z));
            Assert.Equal(0, Generator.GenerateChunk(new ChunkCoord(x >> 4, y >> 4, z >> 4, 0)).GetBlock(x & 15, y & 15, z & 15));
        }
    }

    [Fact]
    public void HallsAreOnlyUnderIslands()
    {
        using var plain = new EngineSession(new GameSettings { Seed = 1 });
        Assert.Empty(plain.TerrainGenerator.Caverns!.Halls);
        Assert.Null(plain.TerrainGenerator.Islands);
        Assert.Contains(CavernDefinition.Shipped, d => d.UnderIslands);
    }
}
