using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

public class GlassMeshingTests : EngineTestBase
{
    private ushort Glass => Session.BlockRegistry.GetBlockId("core:glass");
    private ushort Water => Session.BlockRegistry.FluidId;

    private uint Faces(ushort[] blocks)
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        using var mesher = new Lod0Mesher(coord, new ChunkData(coord, blocks), Provider, Session.BlockRegistry);
        return mesher.FaceCount;
    }

    [Fact]
    public void GlassAndWaterAreSeeThroughButStoneIsNot()
    {
        var registry = Session.BlockRegistry;
        Assert.True(registry.IsSeeThrough(Glass));
        Assert.True(registry.IsSeeThrough(Water));
        Assert.False(registry.IsSeeThrough(Stone));
        Assert.Contains(Glass, registry.SeeThroughBlocks.ToArray());
        // Glass lets light through, so grass under it stays grass, and bodies still collide with it.
        Assert.True(registry.IsTransparent(Glass));
        Assert.True(registry.IsSolid(Glass));
    }

    [Fact]
    public void FacesBehindGlassAreKeptAndFacesBetweenGlassBlocksAreCulled()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex(8, 8, 8)] = Stone;
        foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
            blocks[ChunkData.ToIndex(8 + dx, 8 + dy, 8 + dz)] = Glass;
        // Stone: all 6 faces (seen through the glass). Each glass block: 5 faces to air, none toward the stone.
        Assert.Equal(6u + 6 * 5, Faces(blocks));

        var pane = new ushort[ChunkData.BlockCount];
        for (int x = 4; x < 8; x++) for (int y = 4; y < 8; y++) pane[ChunkData.ToIndex(x, y, 8)] = Glass;
        // A 4x4 pane: front and back 16 each, rim 4 x 4; no faces inside the pane.
        Assert.Equal(16u + 16 + 16, Faces(pane));
    }

    [Fact]
    public void GlassAndWaterShowTheirFacesToEachOther()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex(8, 8, 8)] = Glass;
        blocks[ChunkData.ToIndex(9, 8, 8)] = Water;
        // Two different see-through kinds: all 12 faces.
        Assert.Equal(12u, Faces(blocks));
    }
}
