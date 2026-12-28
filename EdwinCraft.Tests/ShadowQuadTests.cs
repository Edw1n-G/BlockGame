using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

/// <summary>The merged surfaces sun rays meet are the visible faces, no more and no less.</summary>
public class ShadowQuadTests : EngineTestBase
{
    private readonly record struct Quad(int X, int Y, int Z, int Face, int Length, int Breadth, int Box);

    // As ray_faces.comp reads them.
    private static List<Quad> Decode(BaseMesher mesh)
    {
        var quads = new List<Quad>();
        foreach (uint word in mesh.CpuShadowQuads)
        {
            int At(int bit, uint mask) => (int)(word >> bit & mask);
            quads.Add(new(At(0, 15), At(4, 15), At(8, 15), At(12, 7), At(15, 15) + 1, At(19, 15) + 1, At(23, 7)));
        }
        return quads;
    }

    private static IEnumerable<(int X, int Y, int Z, int Face, int Box)> Blocks(Quad q)
    {
        for (int along = 0; along < q.Length; along++)
        for (int across = 0; across < q.Breadth; across++)
            yield return q.Face switch
            {
                1 => (q.X + across, q.Y, q.Z + along, 1, q.Box),
                3 => (q.X + across, q.Y + along, q.Z, 3, q.Box),
                _ => (q.X, q.Y + across, q.Z + along, q.Face, q.Box)
            };
    }

    [Theory]
    [InlineData(0, 0.5)]
    [InlineData(0, 0.95)]
    [InlineData(1, 0.5)]
    [InlineData(3, 0.95)]
    public void QuadsCoverTheVisibleFacesOnce(int level, double filled)
    {
        var random = new Random(4);
        string[] names = level == 0
            ? ["core:stone", "core:dirt", "core:glass", "core:water", "core:tree_leaves", "core:bricks_slab", "core:bricks_stairs"] : ["core:stone", "core:dirt", "core:water"];
        ushort[] kinds = [.. names.Where(n => Session.BlockRegistry.TryGetBlockId(n, out _)).Select(Session.BlockRegistry.GetBlockId)];
        Assert.True(kinds.Length >= 3);
        var blocks = new ushort[ChunkData.BlockCount];
        for (int i = 0; i < blocks.Length; i++) if (random.NextDouble() < filled) blocks[i] = random.Next(4) > 0 ? kinds[0] : kinds[random.Next(kinds.Length)];
        var coord = new ChunkCoord(0, 0, 0, (byte)level);
        using var mesh = CreateMesher(level, coord, new ChunkData(coord, blocks));

        bool[] clear = Session.BlockRegistry.LetsLightThrough;
        var expected = new List<(int, int, int, int, int)>();
        uint[] faces = PackedFaceDecoder.Faces(mesh);
        for (int i = 0; i < faces.Length; i += 2)
        {
            var (x, y, z, face) = ((int)(faces[i] & 15), (int)(faces[i] >> 4 & 15), (int)(faces[i] >> 8 & 15), (int)(faces[i] >> 12 & 7));
            if (face is BlockRegistry.Top or BlockRegistry.Front || clear[blocks[ChunkData.ToIndex(x, y, z)]]) continue;
            expected.Add((x, y, z, face, (int)(faces[i + 1] >> 12 & 7)));
        }
        var quads = Decode(mesh);
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Order(), quads.SelectMany(Blocks).Order());
        Assert.True(quads.Count < expected.Count);
        if (level > 0)
            Assert.All(quads, q => Assert.Single(Blocks(q).Select(b => (b.X >> 3, b.Y >> 3, b.Z >> 3)).Distinct()));
    }

    [Fact]
    public void AFlatWallIsOneQuad()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++) blocks[ChunkData.ToIndex(5, y, z)] = Stone;
        using var mesh = CreateMesher(0, default, new ChunkData(default, blocks));
        Assert.Contains(new Quad(5, 0, 0, BlockRegistry.Left, 16, 16, 0), Decode(mesh));
        Assert.Contains(new Quad(5, 0, 0, BlockRegistry.Right, 16, 16, 0), Decode(mesh));
        // The mesh stays whole records, and what is drawn is told apart from what casts shadows.
        Assert.Equal((int)mesh.FaceCount * 2, mesh.CpuFaces.Length);
        Assert.True(mesh.RecordCount * 2 >= mesh.CpuFaces.Length + mesh.CpuShadowQuads.Length);
    }
}
