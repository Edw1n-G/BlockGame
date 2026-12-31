using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

/// <summary>The bitmask meshers must produce exactly the faces of a plain per-block mesher, grouped by direction.</summary>
public class BitmaskMeshingTests : EngineTestBase
{
    [Theory]
    [InlineData(1, 0.0, false)]
    [InlineData(2, 0.5, false)]
    [InlineData(3, 0.85, false)]
    [InlineData(4, 0.5, true)]
    [InlineData(5, 0.3, true)]
    [InlineData(6, 1.0, false)]
    public void SameFacesAsThePerBlockMesher(int seed, double fill, bool mixed)
    {
        var random = new Random(seed);
        var registry = Session.BlockRegistry;
        ushort[] palette = mixed
            ? [Stone, registry.GetBlockId("core:glass"), registry.FluidId, registry.GetBlockId("core:iron_lamp"), registry.GetBlockId("core:dirt")]
            : [Stone, registry.GetBlockId("core:dirt"), registry.GetBlockId("core:grass")];
        for (int i = 0; i < 27; i++)
        {
            var coord = new ChunkCoord(i / 9 - 1, i / 3 % 3 - 1, i % 3 - 1, 0);
            if (i != 13 && random.NextDouble() < 0.15) { AddChunk(coord); continue; } // some neighbors all air
            var blocks = new ushort[ChunkData.BlockCount];
            for (int b = 0; b < blocks.Length; b++)
            {
                // Terrain-like: denser at the bottom, with noise.
                int y = (b >> 4) & 15;
                double p = fill * (1.2 - y / 16.0) + (random.NextDouble() - 0.5) * 0.6;
                if (p > 0.5) blocks[b] = palette[random.Next(palette.Length)];
            }
            AddChunk(coord, blocks);
        }
        var center = Provider.Chunkdata[new ChunkCoord(0, 0, 0, 0)];
        using var reference = new ReferenceLod0Mesher(center.Coord, center, Provider, registry);
        using var bitmask = new Lod0Mesher(center.Coord, center, Provider, registry);

        Assert.Equal(Records(reference).OrderBy(r => r), Records(bitmask).OrderBy(r => r));
        AssertGrouped(bitmask);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void CoarseMesherEmitsEveryFaceTowardAirGroupedByDirection(byte lod)
    {
        var random = new Random(lod);
        for (int i = 0; i < 27; i++)
        {
            var blocks = new ushort[ChunkData.BlockCount];
            for (int b = 0; b < blocks.Length; b++) if (random.Next(3) == 0) blocks[b] = Stone;
            AddChunk(new ChunkCoord(i / 9 - 1, i / 3 % 3 - 1, i % 3 - 1, lod), blocks);
        }
        var center = Provider.Chunkdata[new ChunkCoord(0, 0, 0, lod)];
        using var mesh = new CoarseLodMesher(center.Coord, center, Provider, Session.BlockRegistry);

        ushort At(int x, int y, int z) =>
            Provider.Chunkdata[new ChunkCoord(x >> 4, y >> 4, z >> 4, lod)].GetBlock(x & 15, y & 15, z & 15);
        (int X, int Y, int Z)[] directions = [(0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1), (-1, 0, 0), (1, 0, 0)];
        var expected = new List<ulong>();
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
        for (int face = 0; face < 6; face++)
        {
            var (dx, dy, dz) = directions[face];
            if (At(x, y, z) == 0 || At(x + dx, y + dy, z + dz) != 0) continue;
            expected.Add((uint)(x | y << 4 | z << 8 | face << 12) | (uint)Session.BlockRegistry.Get(Stone, face) << 15);
        }
        Assert.Equal(expected.Order(), Records(mesh).Order());
        AssertGrouped(mesh);
    }

    [Fact]
    public void SkippedDirectionsNeverHoldAFaceTheCameraCanSee()
    {
        // Every face plane of a chunk against cameras around and inside it.
        float[] positions = [-40, -0.5f, 0, 0.5f, 1, 1.01f, 8, 14.99f, 15, 15.5f, 16, 16.5f, 60];
        foreach (float x in positions) foreach (float y in positions) foreach (float z in positions)
        {
            int mask = FaceGroups.VisibleMask(new(x, y, z));
            for (int group = 0; group < FaceGroups.Count; group++)
            {
                int face = FaceGroups.StorageOrder[group];
                float camera = face < 2 ? y : face < 4 ? z : x;
                bool positive = face is 0 or 2 or 5;
                bool seen = Enumerable.Range(0, 16).Any(cell => positive ? camera > cell + 1 : camera < cell);
                Assert.Equal(seen, (mask & (1 << group)) != 0);
            }
        }
    }

    // Every record sits in its direction's range.
    private static void AssertGrouped(BaseMesher mesh)
    {
        var records = Records(mesh);
        Assert.True(mesh.Groups.IsGrouped);
        Assert.Equal(0, mesh.Groups.Start(0));
        for (int group = 0; group < FaceGroups.Count; group++)
            for (int i = mesh.Groups.Start(group); i < mesh.Groups.Start(group + 1); i++)
                Assert.Equal(FaceGroups.StorageOrder[group], (int)((records[i] >> 12) & 7));
        Assert.Equal(records.Length, mesh.Groups.Start(FaceGroups.Count));
    }

    private static ulong[] Records(BaseMesher mesh)
    {
        var words = EdwinCraft.Benchmarks.Workloads.PackedFaceDecoder.Faces(mesh);
        var result = new ulong[words.Length / 2];
        for (int i = 0; i < result.Length; i++) result[i] = words[2 * i] | (ulong)words[2 * i + 1] << 32;
        return result;
    }
}
