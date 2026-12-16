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
        var edits = new Edits(pillar, full);

        var data = session.TerrainGenerator.GenerateChunk(far, edits);
        Assert.False(data.IsUniform);
        Assert.NotNull(data.Blocks);
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
        {
            bool expected = x == 0 && z == 0 && y < 8 || x >= 8 && y >= 8 && z >= 8;
            Assert.Equal(expected ? stone : 0, data.GetBlock(x, y, z));
        }
        // Blocky LOD2 and up still come from the generator.
        Assert.Null(session.TerrainGenerator.GenerateChunk(new ChunkCoord(0, 10, 0, 2), edits).Blocks);
        // Without an edit nearby, nothing changes.
        Assert.Null(session.TerrainGenerator.GenerateChunk(new ChunkCoord(8, 20, 8, 1), edits).Blocks);
    }

    [Fact]
    public void SmoothChunksTurnEditedChildrenIntoSurfaces()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Biomes = false });
        ushort stone = session.BlockRegistry.GetBlockId("core:stone");
        // A 2x2x2-chunk cube of stone high in the sky, inside the LOD2 node (0, 10, 0) (blocks 0..63, 640..703).
        var cube = new List<ChunkData>();
        for (int x = 0; x < 2; x++) for (int y = 40; y < 42; y++) for (int z = 0; z < 2; z++)
            cube.Add(new ChunkData(new ChunkCoord(x, y, z, 0), Blocks((_, _, _) => stone)));
        var edits = new Edits([.. cube]);

        var node = new ChunkCoord(0, 10, 0, 2);
        var plain = session.TerrainGenerator.GenerateSmoothChunk(node);
        Assert.Null(plain.SmoothTriangles);
        var data = session.TerrainGenerator.GenerateSmoothChunk(node, edits);
        Assert.False(data.IsUniform);
        Assert.NotNull(data.SmoothTriangles);
        // Corners of the non-skirt triangles stay around the cube: cells 0..8 (32 blocks at step 4), give or take one.
        int end = data.SmoothSkirtStart ?? data.SmoothTriangles!.Length;
        Assert.True(end > 0);
        for (int w = 0; w < end; w += 4)
        for (int c = 0; c < 3; c++)
        {
            var p = Core.Terrain.Meshing.SurfaceNets.Decode(data.SmoothTriangles![w + c]);
            Assert.InRange(p.X, -1f, 9f);
            Assert.InRange(p.Y, -1f, 9f);
            Assert.InRange(p.Z, -1f, 9f);
        }
        // Levels above MaxSmoothLevel leave edits out.
        var high = new ChunkCoord(0, 1, 0, 5);
        Assert.Equal(session.TerrainGenerator.GenerateSmoothChunk(high).SmoothTriangles,
            session.TerrainGenerator.GenerateSmoothChunk(high, edits).SmoothTriangles);
    }

    private sealed class Edits(params ChunkData[] chunks) : IEditedTerrain
    {
        public ChunkData? Edited(ChunkCoord coord) => chunks.FirstOrDefault(c => c.Coord.Equals(coord));

        public bool AnyWithin(ChunkCoord node) => chunks.Any(c =>
            c.Coord.X >> node.LodLevel == node.X && c.Coord.Y >> node.LodLevel == node.Y && c.Coord.Z >> node.LodLevel == node.Z);
    }
}
