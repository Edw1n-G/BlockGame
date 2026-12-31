using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

public class BlockLightTests : EngineTestBase
{
    private ushort Lantern => Session.BlockRegistry.GetBlockId("core:lantern");

    private static ushort[]?[] Centre(ushort[] blocks)
    {
        var hood = new ushort[]?[27];
        hood[13] = blocks;
        return hood;
    }

    private BlockLight? Compute(ushort[]?[] hood)
    {
        var registry = Session.BlockRegistry;
        return BlockLight.Compute(hood, registry.LightEmitters.ToArray(), registry.GetLightEmission, id => id == 0);
    }

    [Fact]
    public void LanternEmitsLightAndOrdinaryBlocksDoNot()
    {
        Assert.Equal(14, Session.BlockRegistry.GetLightEmission(Lantern));
        Assert.Equal(0, Session.BlockRegistry.GetLightEmission(Stone));
        Assert.Equal(0, Session.BlockRegistry.GetLightEmission(0));
        Assert.Contains(Lantern, Session.BlockRegistry.LightEmitters.ToArray());
    }

    [Fact]
    public void NoEmitterMeansNoLightPass()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        Array.Fill(blocks, Stone);
        Assert.Null(Compute(Centre(blocks)));
    }

    [Fact]
    public void LightFallsOffOneLevelPerBlockAndCrossesIntoNeighbours()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex(15, 8, 8)] = Lantern;
        using var light = Compute(Centre(blocks))!;
        Assert.Equal(14, light.At(15, 8, 8));
        Assert.Equal(13, light.At(14, 8, 8));
        Assert.Equal(12, light.At(14, 9, 8));
        Assert.Equal(13, light.At(16, 8, 8)); // unloaded neighbour chunk counts as open
        Assert.Equal(4, light.At(5, 8, 8));
        Assert.Equal(0, light.At(0, 8, 8));
    }

    [Fact]
    public void SolidBlocksStopLight()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex(8, 8, 8)] = Lantern;
        // Hollow stone box around the lantern: every cell outside it stays dark.
        for (int x = 6; x <= 10; x++) for (int y = 6; y <= 10; y++) for (int z = 6; z <= 10; z++)
            if (x is 6 or 10 || y is 6 or 10 || z is 6 or 10) blocks[ChunkData.ToIndex(x, y, z)] = Stone;
        using var light = Compute(Centre(blocks))!;
        Assert.Equal(12, light.At(9, 9, 8));
        Assert.Equal(0, light.At(6, 8, 8));
        Assert.Equal(0, light.At(5, 8, 8));
        Assert.Equal(0, light.At(11, 11, 11));
    }

    private static uint LightOfFace(BaseMesher mesher, int x, int y, int z, int face)
    {
        var faces = mesher.CpuFaces;
        for (int i = 0; i < faces.Length; i += 2)
        {
            uint w = faces[i];
            if ((w & 15) == x && ((w >> 4) & 15) == y && ((w >> 8) & 15) == z && ((w >> 12) & 7) == face)
                return (faces[i + 1] >> 8) & 15;
        }
        throw new InvalidOperationException("face not found");
    }

    [Fact]
    public void MeshedFacesCarryTheLightOfTheCellTheyFace()
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) blocks[ChunkData.ToIndex(x, 4, z)] = Stone;
        using (var dark = new Lod0Mesher(coord, new ChunkData(coord, (ushort[])blocks.Clone()), Provider, Session.BlockRegistry))
            Assert.Equal(0u, LightOfFace(dark, 8, 4, 8, 0));

        blocks[ChunkData.ToIndex(8, 6, 8)] = Lantern;
        using var lit = new Lod0Mesher(coord, new ChunkData(coord, blocks), Provider, Session.BlockRegistry);
        Assert.Equal(13u, LightOfFace(lit, 8, 4, 8, 0)); // floor top under the lantern looks into (8,5,8)
        Assert.Equal(10u, LightOfFace(lit, 11, 4, 8, 0));
        // The lantern is a model, which is as bright as its own cell.
        Assert.Equal(14u, lit.CpuFaces[(lit.CpuFaces.Length / 2 - 1) * 2 + 1] >> 8 & 15);

        blocks[ChunkData.ToIndex(8, 6, 8)] = Session.BlockRegistry.GetBlockId("core:iron_lamp");
        using var cube = new Lod0Mesher(coord, new ChunkData(coord, blocks), Provider, Session.BlockRegistry);
        Assert.Equal(14u, LightOfFace(cube, 8, 6, 8, 0)); // the lamp's own top
    }
}
