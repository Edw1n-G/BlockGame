using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Diagnostics;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public class WaterMeshingTests : EngineTestBase
{
    private ushort Water => Session.BlockRegistry.FluidId;

    private uint Faces(ushort[] blocks)
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        using var mesher = new Lod0Mesher(coord, new ChunkData(coord, blocks), Provider, Session.BlockRegistry);
        return mesher.FaceCount;
    }

    [Fact]
    public void SolidFacesNextToWaterAreKeptAndWaterFacesOnlyBorderAir()
    {
        Assert.NotEqual(0, Water);
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex(8, 8, 8)] = Stone;
        foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
            blocks[ChunkData.ToIndex(8 + dx, 8 + dy, 8 + dz)] = Water;
        // Stone: all 6 faces (water is see-through). Each water block: 5 faces to air, none to stone.
        Assert.Equal(6u + 6 * 5, Faces(blocks));
    }

    [Fact]
    public void SolidFacesTowardWaterInANeighborChunkAreKept()
    {
        var water = new ushort[ChunkData.BlockCount];
        Array.Fill(water, Water);
        AddChunk(new ChunkCoord(0, 1, 0, 0), water);
        var floor = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) floor[ChunkData.ToIndex(x, 15, z)] = Stone;
        // Only the stone layer: 256 top faces under the water chunk, 256 bottom faces, 64 unloaded sides.
        Assert.Equal(256u + 256 + 4 * 16, Faces(floor));
        AddChunk(new ChunkCoord(0, 1, 0, 0), new ushort[ChunkData.BlockCount].Select(_ => Stone).ToArray());
        Assert.Equal(256u + 4 * 16, Faces(floor));
    }

    [Fact]
    public void FacesBetweenWaterBlocksAreCulled()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        Array.Fill(blocks, Water);
        // Neighbor chunks are not loaded, so only the 6 chunk sides (16 x 16 each) are open.
        Assert.Equal(6u * 16 * 16, Faces(blocks));
    }

    [Fact]
    public void SeeThroughWaterIsOnByDefaultClonedAndOffForFrameBenchmarks()
    {
        Assert.True(new GameSettings().SeeThroughWater);
        Assert.False(new GameSettings { SeeThroughWater = false }.Clone().SeeThroughWater);
        Assert.False(FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().SeeThroughWater);
    }
}

public class ShaderDefineTests
{
    [Fact]
    public void DefinesGoRightAfterTheVersionLine()
    {
        Assert.Equal("#version 460 core\n#define A\n#define B\nvoid main(){}",
            EdwinCraft.Graphics.Shader.InsertDefines("#version 460 core\nvoid main(){}", ["A", "B"]));
        Assert.Equal("x", EdwinCraft.Graphics.Shader.InsertDefines("x", []));
    }
}
