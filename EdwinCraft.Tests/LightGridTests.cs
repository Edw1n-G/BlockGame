using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Tests;

public class LightGridTests : EngineTestBase
{
    private const int Middle = LightGrid.Size / 2;
    private readonly Dictionary<ChunkCoord, ChunkData> _chunks = [];
    private static readonly ChunkCoord Corner = LightGrid.CornerAround(Vector3.Zero);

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
        grid.Compute(Corner, above: 2, coord => _chunks.GetValueOrDefault(coord), Session.BlockRegistry);
        return grid;
    }

    private static (int Sky, int Lamp) At(LightGrid grid, int x, int y, int z) => grid.At(x + Middle, y + Middle, z + Middle);

    [Fact]
    public void TheSkyLightsAShaftToItsGroundAndFadesInATunnel()
    {
        // A shaft of one block down to -10, and from there a tunnel along x.
        var grid = Compute((x, y, z) => z == 0 && (x == 0 && y is < 0 and >= -10 || y == -10 && x is > 0 and < 25) ? 0 : null);
        Assert.Equal((15, 0), At(grid, 5, 0, 5));
        Assert.Equal((15, 0), At(grid, 0, -10, 0));
        Assert.Equal((14, 0), At(grid, 1, -10, 0));
        Assert.Equal((5, 0), At(grid, 10, -10, 0));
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
        Assert.Equal(15, At(grid, 11, 5, 0).Sky);
        Assert.Equal(14, At(grid, 10, 5, 0).Sky);
        Assert.Equal(4, At(grid, 0, 5, 0).Sky);
    }

    [Fact]
    public void TheGridIsCenteredWithinHalfAChunk()
    {
        foreach (float at in new[] { 0f, 7.9f, 8f, 100.5f, -8.1f, -300f })
        {
            float middle = LightGrid.CornerAround(new Vector3(at)).X * 16 + Middle;
            Assert.True(MathF.Abs(at - middle) <= 8);
        }
    }

    [Fact]
    public void TheShaderKnowsTheSize()
    {
        string shader = File.ReadAllText(EdwinCraft.Graphics.Vulkan.Shader.PathOf("light_grid.glsl"));
        Assert.Contains($"LIGHT_GRID_SIZE = {LightGrid.Size}.0;", shader);
    }
}
