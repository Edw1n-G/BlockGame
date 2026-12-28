using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Generation.Noise;

namespace EdwinCraft.Tests;

public class LightGridTests : EngineTestBase
{
    private const int Middle = SkyLight.Size / 2;
    private readonly Dictionary<ChunkCoord, ChunkData> _chunks = [];
    private static readonly ChunkCoord Corner = new LightGrid().CornerAround(Vector3.Zero);

    /// <summary>The grid around the world's origin over solid ground whose surface is at y = 0, with cells changed in it.</summary>
    private LightGrid Compute(Func<int, int, int, ushort?> changes)
    {
        for (int cx = -2; cx < 2; cx++)
        for (int cy = -2; cy < 6; cy++)
        for (int cz = -2; cz < 2; cz++)
        {
            var blocks = new ushort[ChunkData.BlockCount];
            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
            for (int z = 0; z < 16; z++)
                blocks[ChunkData.ToIndex(x, y, z)] = changes(cx * 16 + x, cy * 16 + y, cz * 16 + z) ?? (cy < 0 ? Stone : (ushort)0);
            var coord = new ChunkCoord(cx, cy, cz, 0);
            _chunks[coord] = new ChunkData(coord, blocks);
        }
        var grid = new LightGrid();
        grid.Compute(Corner, coord => _chunks.GetValueOrDefault(coord), Session.BlockRegistry);
        return grid;
    }

    private static (int Sky, int Lamp) At(LightGrid grid, int x, int y, int z) => grid.At(x + Middle, y + Middle, z + Middle);

    [Fact]
    public void TheSkyLightsAShaftToItsGroundAndFadesInATunnel()
    {
        // A shaft of one block down to -10, and from there a tunnel along x.
        var grid = Compute((x, y, z) => z == 0 && (x == 0 && y is < 0 and >= -10 || y == -10 && x is > 0 and < 25) ? 0 : null);
        Assert.Equal((60, 0), At(grid, 5, 0, 5));
        Assert.Equal((60, 0), At(grid, 0, -10, 0));
        Assert.Equal((56, 0), At(grid, 1, -10, 0));
        Assert.Equal((20, 0), At(grid, 10, -10, 0));
        Assert.Equal((0, 0), At(grid, 20, -10, 0));
        Assert.Equal((0, 0), At(grid, 0, -11, 0)); // rock
    }

    [Fact]
    public void LanternsLightCavesAndGlassLetsLightThrough()
    {
        ushort lantern = Session.BlockRegistry.GetBlockId("core:lantern"), glass = Session.BlockRegistry.GetBlockId("core:glass");
        var grid = Compute((x, y, z) => (x, y, z) switch
        {
            (0, -20, 0) => lantern,
            ( > 0 and < 5, -20, 0) => 0,
            (5, -20, 0) => glass,
            (6, -20, 0) => 0,
            _ => null
        });
        Assert.Equal((0, 13), At(grid, 1, -20, 0));
        Assert.Equal((0, 9), At(grid, 5, -20, 0));
        Assert.Equal((0, 8), At(grid, 6, -20, 0));
        Assert.Equal((0, 0), At(grid, 7, -20, 0));
    }

    [Fact]
    public void ARoofAboveTheGridStillShades()
    {
        // The grid ends at y = 64; the roof covers x from -10 to 10 at 70.
        var grid = Compute((x, y, z) => y == 70 && Math.Abs(x) <= 10 ? Stone : null);
        Assert.Equal(60, At(grid, 11, 5, 0).Sky);
        Assert.Equal(56, At(grid, 10, 5, 0).Sky);
        Assert.Equal(16, At(grid, 0, 5, 0).Sky);
    }

    /// <summary>Hills, a wide roof of rock with holes and a cave: whether a block is solid.</summary>
    private static bool Rock(int x, int y, int z)
    {
        float ground = 12 * MathF.Sin(x * 0.03f) + 10 * MathF.Cos(z * 0.025f);
        if (y < ground) return !(y > -40 && y < -20 && Math.Abs(x) < 60);
        return y is > 90 and < 130 && MathF.Sin(x * 0.02f) + MathF.Sin(z * 0.017f) > -0.6f;
    }

    /// <summary>The chunks of all levels as they are loaded around a player: full resolution only close by.</summary>
    private Func<ChunkCoord, ChunkData?> LoadedAround(Vector3 player, int chunks, Func<int, int, int, bool>? solid = null) => coord =>
    {
        int step = 1 << coord.LodLevel, size = 16 * step;
        var middle = new Vector3(coord.X, coord.Y, coord.Z) * size + new Vector3(size / 2f);
        if (coord.LodLevel == 0 && Vector3.Distance(middle, player) > chunks * 16) return null;
        var blocks = new ushort[ChunkData.BlockCount];
        for (int i = 0; i < blocks.Length; i++)
            if ((solid ?? Rock)(coord.X * size + (i >> 8) * step, coord.Y * size + (i >> 4 & 15) * step, coord.Z * size + (i & 15) * step)) blocks[i] = Stone;
        return coord.LodLevel == 0 ? new ChunkData(coord, blocks)
            : ChunkData.Far(coord, null, null, uniform: false, solid: SolidParts.Of(blocks, Session.BlockRegistry.PassesLight));
    };

    private (LightGrid Near, FarSkyLight Far) LightAround(Vector3 player, Func<int, int, int, bool>? solid = null)
    {
        var far = new FarSkyLight(1);
        far.Compute(far.CornerAround(player), LoadedAround(player, 0, solid), Session.BlockRegistry);
        var near = new LightGrid(far);
        near.Compute(near.CornerAround(player), LoadedAround(player, 30, solid), Session.BlockRegistry);
        return (near, far);
    }

    [Fact]
    public void AnOpenOverhangIsMuchLighterThanAClosedCave()
    {
        // A roof 50 blocks above the ground, open or with walls all around; and a tunnel under the open one.
        static bool Overhang(int x, int y, int z) => y < 0 && !(y is > -6 and < -1 && Math.Abs(z) < 3) || y is >= 50 and < 80 && Math.Abs(x) < 60 && Math.Abs(z) < 60;
        static bool Cave(int x, int y, int z) => Overhang(x, y, z) || y is >= 0 and < 80 && Math.Abs(x) < 60 && Math.Abs(z) < 60 && (Math.Abs(x) > 40 || Math.Abs(z) > 40);
        var (open, openFar) = LightAround(new(0, 20, 0), Overhang);
        var (closed, closedFar) = LightAround(new(0, 20, 0), Cave);
        // The shader squares light: at least a quarter of full daylight against at most a twenty-fifth.
        const int bright = SkyLight.Full / 2, dark = SkyLight.Full / 5;
        Assert.InRange(LightAt(open, 0, 2, 0), bright, SkyLight.Full);
        Assert.InRange(LightAt(closed, 0, 2, 0), 0, dark);
        Assert.InRange(LightAt(open, 0, -4, 0), 0, dark);
        int middle = SkyLight.Index(-openFar.Corner.X * 4, 1 - openFar.Corner.Y * 4, -openFar.Corner.Z * 4);
        Assert.InRange(openFar.Cells[middle] / 4, bright, SkyLight.Full);
        Assert.InRange(closedFar.Cells[middle] / 4, 0, dark);
    }

    [Fact]
    public void APlaceIsAsLightFromAnywhere()
    {
        Vector3 one = new(-20, 30, 10), other = new(25, 40, -30);
        var (a, _) = LightAround(one);
        var (b, _) = LightAround(other);
        var seen = new HashSet<int>();
        for (int x = -30; x < 30; x += 3)
        for (int y = -12; y < 90; y += 3)
        for (int z = -30; z < 30; z += 3)
        {
            int light = LightAt(a, x, y, z);
            Assert.Equal(light, LightAt(b, x, y, z));
            seen.Add(light);
        }
        Assert.Contains(SkyLight.Full, seen);
        Assert.Contains(0, seen);
    }

    private static int LightAt(LightGrid grid, int x, int y, int z) => grid.At(x - grid.Corner.X * 16, y - grid.Corner.Y * 16, z - grid.Corner.Z * 16).Sky;

    [Fact]
    public void FarLightGoesOnWhereTheNearOneEnds()
    {
        Vector3 player = new(0, 40, 0);
        var (near, far) = LightAround(player);
        double difference = 0;
        int count = 0;
        for (int x = -44; x < 48; x += 8)
        for (int z = -44; z < 48; z += 8)
        for (int y = -20; y < 90; y += 8)
        {
            if (Rock(x, y, z) || Rock(x, y - 8, z)) continue;
            int cell = SkyLight.Index((x - far.Corner.X * 32) / 8, (y - far.Corner.Y * 32) / 8, (z - far.Corner.Z * 32) / 8);
            difference += Math.Abs(far.Cells[cell] / 4 - LightAt(near, x, y, z));
            count++;
        }
        Assert.True(count > 500);
        Assert.InRange(difference / count, 0, 0.06 * SkyLight.Full);
    }

    [Fact]
    public void ChunksThatAreNotLoadedShadeAsTheFarOnesAroundThem()
    {
        // Only two chunks around the player: neither the roof nor most of the ground is loaded in full.
        Vector3 player = new(0, 40, 0);
        var (whole, part) = (new LightGrid(), new LightGrid());
        whole.Compute(whole.CornerAround(player), LoadedAround(player, 30), Session.BlockRegistry);
        part.Compute(part.CornerAround(player), LoadedAround(player, 2), Session.BlockRegistry);
        double difference = 0;
        int count = 0;
        for (int x = -60; x < 60; x += 4)
        for (int z = -60; z < 60; z += 4, count++)
            difference += Math.Abs(LightAt(part, x, 30, z) - LightAt(whole, x, 30, z));
        Assert.InRange(difference / count, 0, 0.06 * SkyLight.Full);
    }

    [Fact]
    public void SolidPartsOfAChunkAreFoundInCoarserOnes()
    {
        // The upper half of a LOD2 chunk is rock.
        var blocks = new ushort[ChunkData.BlockCount];
        for (int i = 0; i < blocks.Length; i++) if ((i >> 4 & 15) >= 8) blocks[i] = Stone;
        var data = ChunkData.Far(new ChunkCoord(-1, 0, 0, 2), null, null, uniform: false, solid: SolidParts.Of(blocks, Session.BlockRegistry.PassesLight));
        ChunkData? Chunk(ChunkCoord coord) => coord == data.Coord ? data : null;
        var own = SolidParts.Find(data.Coord, Chunk)!.Value;
        Assert.True(own[0, 2, 3] && !own[0, 1, 3]);
        Assert.Equal(ulong.MaxValue, SolidParts.Find(new ChunkCoord(-1, 1, 1, 1), Chunk)!.Value.Bits);
        Assert.Equal(0ul, SolidParts.Find(new ChunkCoord(-4, 1, 0, 0), Chunk)!.Value.Bits);
        Assert.Equal(ulong.MaxValue, SolidParts.Find(new ChunkCoord(-4, 2, 0, 0), Chunk)!.Value.Bits);
        Assert.Null(SolidParts.Find(new ChunkCoord(4, 2, 0, 0), Chunk));
    }

    [Theory]
    [InlineData(2)] // blocky
    [InlineData(5)] // smooth
    public void FarChunksOfTheWorldKnowWhereTheyAreSolid(byte level)
    {
        var settings = new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld };
        var generator = new TerrainGenerator(new NoiseCalculator(settings), settings, Session.BlockRegistry);
        SolidParts Parts(ChunkCoord coord) => (coord.LodLevel >= GameSettings.FirstSmoothLodLevel ? generator.GenerateSmoothChunk(coord) : generator.GenerateChunk(coord)).SolidParts;
        int same = 0, solid = 0, count = 0;
        for (int x = -2; x < 2; x++)
        for (int y = -1; y < 1; y++)
        for (int z = -2; z < 2; z++)
        {
            var parts = Parts(new ChunkCoord(x >> 1, y >> 1, z >> 1, level)).Octant(x & 1, y & 1, z & 1);
            var finer = Parts(new ChunkCoord(x, y, z, (byte)(level - 1)));
            same += BitOperations.PopCount(~(parts.Bits ^ finer.Bits));
            solid += BitOperations.PopCount(finer.Bits);
            count += 64;
        }
        Assert.InRange(solid, count / 10, count * 9 / 10);
        Assert.InRange(same, count * 8 / 10, count);
    }

    [Fact]
    public void TheGridIsCenteredWithinHalfAChunk()
    {
        foreach (float at in new[] { 0f, 7.9f, 8f, 100.5f, -8.1f, -300f })
        {
            float middle = new LightGrid().CornerAround(new Vector3(at)).X * 16 + Middle;
            Assert.True(MathF.Abs(at - middle) <= 8);
        }
    }

    [Fact]
    public void TheShaderKnowsTheSize()
    {
        string shader = File.ReadAllText(EdwinCraft.Graphics.Vulkan.Shader.PathOf("light_grid.glsl"));
        Assert.Contains($"LIGHT_GRID_SIZE = {SkyLight.Size}.0;", shader);
        ILightCube[] cubes = [new LightGrid(), .. Enumerable.Range(1, EdwinCraft.Graphics.LightGridTexture.FarCubes).Select(i => new FarSkyLight((byte)i))];
        Assert.Contains($"LIGHT_CELLS = vec{cubes.Length}({string.Join(", ", cubes.Select(c => $"{c.Blocks() / SkyLight.Size}.0"))});", shader);
        Assert.Contains($"uLightGrid[{cubes.Length}];", shader);
    }
}
