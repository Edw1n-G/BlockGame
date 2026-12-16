using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Tests;

public class LodMipperTests
{
    private static ushort[] Blocks(Func<int, int, int, ushort> at)
    {
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            blocks[ChunkData.ToIndex(x, y, z)] = at(x, y, z);
        return blocks;
    }

    [Fact]
    public void ACellIsSolidWhenHalfItsBlocksAreAndTakesTheCommonestBlock()
    {
        Assert.Equal(0, LodMipper.Mip(null, 0, 0, 0));
        // Ground up to y = 1 (one layer of the cell at y 0..1): solid, like the generator's sample at the lower block.
        Assert.Equal(3, LodMipper.Mip(Blocks((_, y, _) => y < 1 ? (ushort)3 : (ushort)0), 0, 0, 0));
        // Three of eight: air.
        Assert.Equal(0, LodMipper.Mip(Blocks((x, y, z) => y == 0 && x + z < 2 ? (ushort)3 : (ushort)0), 0, 0, 0));
        // Grass over dirt is a tie: the upper block wins, since it is the one seen from above.
        Assert.Equal(5, LodMipper.Mip(Blocks((_, y, _) => y % 2 == 1 ? (ushort)5 : (ushort)4), 2, 4, 6));
        // Otherwise the commonest.
        Assert.Equal(4, LodMipper.Mip(Blocks((x, y, _) => y % 2 == 1 && x % 2 == 0 ? (ushort)5 : (ushort)4), 0, 0, 0));
    }

    [Fact]
    public void FarChunksMipEditedChildrenInsteadOfTheGeneratedTerrain()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Biomes = false });
        ushort stone = session.BlockRegistry.GetBlockId("core:stone");
        // High in the sky the generator has nothing; two edited children there: a 2x2 pillar and a solid chunk.
        var far = new ChunkCoord(0, 20, 0, 1);
        Assert.Null(session.TerrainGenerator.GenerateChunk(far).Blocks);
        var pillar = new ChunkData(new ChunkCoord(0, 40, 0, 0), Blocks((x, _, z) => x < 2 && z < 2 ? stone : (ushort)0));
        var full = new ChunkData(new ChunkCoord(1, 41, 1, 0), Blocks((_, _, _) => stone));
        ChunkData? Edited(ChunkCoord c) => c.Equals(pillar.Coord) ? pillar : c.Equals(full.Coord) ? full : null;

        var data = session.TerrainGenerator.GenerateChunk(far, Edited);
        Assert.False(data.IsUniform);
        Assert.NotNull(data.Blocks);
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
        {
            bool expected = x == 0 && z == 0 && y < 8 || x >= 8 && y >= 8 && z >= 8;
            Assert.Equal(expected ? stone : 0, data.GetBlock(x, y, z));
        }
        // LOD2 and up still come from the generator.
        Assert.Null(session.TerrainGenerator.GenerateChunk(new ChunkCoord(0, 10, 0, 2), Edited).Blocks);
    }
}
