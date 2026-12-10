using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

public class SurfaceNetsTests : EngineTestBase
{
    private static float[] Field(Func<Vector3, float> density, Vector3 offset = default)
    {
        var field = new float[SurfaceNets.PointCount];
        for (int z = -1; z <= 16; z++) for (int y = -1; y <= 16; y++) for (int x = -1; x <= 16; x++)
            field[(x + 1) + (y + 1) * SurfaceNets.Points + (z + 1) * SurfaceNets.Points * SurfaceNets.Points] =
                density(new Vector3(x, y, z) + offset);
        return field;
    }

    private static List<(Vector3 A, Vector3 B, Vector3 C, uint Info)> Triangles(List<uint> words)
    {
        var result = new List<(Vector3, Vector3, Vector3, uint)>();
        for (int i = 0; i < words.Count; i += SurfaceNets.WordsPerTriangle)
            result.Add((SurfaceNets.Decode(words[i]), SurfaceNets.Decode(words[i + 1]), SurfaceNets.Decode(words[i + 2]), words[i + 3]));
        return result;
    }

    [Fact]
    public void ASolidBallGivesAClosedSurfaceFacingOutwards()
    {
        var center = new Vector3(7.3f, 8.1f, 6.6f);
        // Negative inside: solid, like the generator.
        var field = Field(p => Vector3.Distance(p, center) - 4.5f);
        var words = new List<uint>();
        SurfaceNets.Build(field, words, (_, _) => 7);
        var triangles = Triangles(words);
        Assert.NotEmpty(triangles);
        var edges = new Dictionary<(Vector3, Vector3), int>();
        foreach (var (a, b, c, info) in triangles)
        {
            Assert.Equal(7u, info & 0xFFFF);
            Vector3 normal = Vector3.Cross(b - a, c - a);
            // Counter-clockwise seen from the air side: the normal points away from the solid centre.
            Assert.True(Vector3.Dot(normal, (a + b + c) / 3 - center) > 0);
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = p.X < q.X || (p.X == q.X && (p.Y < q.Y || (p.Y == q.Y && p.Z < q.Z))) ? (p, q) : (q, p);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
            Assert.All(new[] { a, b, c }, v => Assert.InRange(Vector3.Distance(v, center), 3.5f, 5.5f));
        }
        // Closed: every edge belongs to exactly two triangles.
        Assert.All(edges.Values, count => Assert.Equal(2, count));
    }

    [Fact]
    public void NeighbourChunksMeetWithoutACrack()
    {
        // A ball across the border of two chunks side by side along X: together their triangles close it.
        var center = new Vector3(16.2f, 8.4f, 7.7f);
        Func<Vector3, float> ball = p => Vector3.Distance(p, center) - 5.2f;
        var left = new List<uint>();
        var right = new List<uint>();
        SurfaceNets.Build(Field(ball), left, (_, _) => 1);
        SurfaceNets.Build(Field(ball, new Vector3(16, 0, 0)), right, (_, _) => 1);
        Assert.NotEmpty(left);
        Assert.NotEmpty(right);
        var triangles = Triangles(left).Concat(Triangles(right).Select(t =>
            (t.A + new Vector3(16, 0, 0), t.B + new Vector3(16, 0, 0), t.C + new Vector3(16, 0, 0), t.Info)));
        var edges = new Dictionary<(Vector3, Vector3), int>();
        foreach (var (a, b, c, _) in triangles)
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = p.X < q.X || (p.X == q.X && (p.Y < q.Y || (p.Y == q.Y && p.Z < q.Z))) ? (p, q) : (q, p);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        Assert.All(edges.Values, count => Assert.Equal(2, count));
    }

    [Fact]
    public void TrianglesCarryTheOctantOfTheirEdge()
    {
        var words = new List<uint>();
        SurfaceNets.Build(Field(p => p.Y - 3.5f), words, (_, _) => 1);
        foreach (var (a, b, c, info) in Triangles(words))
        {
            uint octant = (info >> 16) & 7;
            float x = (a.X + b.X + c.X) / 3, z = (a.Z + b.Z + c.Z) / 3;
            Assert.Equal(0u, octant & 2); // y 3.5 is in the lower half
            if (x < 7) Assert.Equal(0u, octant & 4);
            if (x > 8.5f) Assert.Equal(4u, octant & 4);
            if (z < 7) Assert.Equal(0u, octant & 1);
            if (z > 8.5f) Assert.Equal(1u, octant & 1);
        }
    }

    [Fact]
    public void FlatFieldsHaveNoSurface()
    {
        Assert.False(SurfaceNets.HasSurface(Field(_ => -1)));
        Assert.False(SurfaceNets.HasSurface(Field(_ => 1)));
        Assert.True(SurfaceNets.HasSurface(Field(p => p.Y - 4)));
        var words = new List<uint>();
        SurfaceNets.Build(Field(_ => float.NaN), words, (_, _) => 1);
        Assert.Empty(words);
    }

    [Fact]
    public void SmoothChunksComeFromTheGeneratorAndMeshWithoutNeighbours()
    {
        // Search a column of LOD2 chunks for the terrain surface.
        ChunkData? surface = null;
        for (int y = -4; y <= 8 && surface?.SmoothTriangles is null; y++)
            surface = Session.TerrainGenerator.GenerateSmoothChunk(new ChunkCoord(3, y, -2, 2));
        Assert.NotNull(surface);
        Assert.True(surface.IsSmooth);
        Assert.Null(surface.Blocks);
        Assert.NotNull(surface.SmoothTriangles);
        Assert.Equal(0, surface.SmoothTriangles!.Length % SurfaceNets.WordsPerTriangle);

        Provider.Chunkdata[surface.Coord] = surface;
        using var mesh = new SmoothLodMesher(surface.Coord, surface, Provider, Session.BlockRegistry);
        Assert.Equal((uint)(surface.SmoothTriangles.Length / 2), mesh.FaceCount);
        Assert.Equal(4f, mesh.Model.M11);
        Assert.Equal(surface.Coord.X * 64f, mesh.Model.M41);

        // No neighbour exists, yet the chunk can be queued for meshing.
        Provider.RemeshChunk(surface.Coord);
        Assert.True(Provider.QueuedForMeshing.ContainsKey(surface.Coord));
    }

    [Fact]
    public void TheSeaLevelChunkGetsAWaterSurface()
    {
        // Chunk Y -1 ends at sea level (y 0); deep sea far out has water quads on top.
        ushort waterLayer = Session.BlockRegistry.Get(Session.BlockRegistry.GetBlockId("core:water"), 0);
        bool found = false;
        for (int x = -20; x <= 20 && !found; x += 4)
        {
            var chunk = Session.TerrainGenerator.GenerateSmoothChunk(new ChunkCoord(x, -1, 7, 2));
            if (chunk.SmoothTriangles is not { } words) continue;
            for (int i = 0; i < words.Length; i += 4)
                if ((words[i + 3] & 0xFFFF) == waterLayer && SurfaceNets.Decode(words[i]).Y == 16) { found = true; break; }
        }
        Assert.True(found);
    }
}
