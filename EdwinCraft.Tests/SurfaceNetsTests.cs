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
    public void GeneratedSkirtsComeLastSoTheRendererCanLeaveThemOut()
    {
        int found = 0;
        for (int x = -6; x <= 6; x += 2)
        for (int y = -3; y <= 3; y++)
        {
            var chunk = Session.TerrainGenerator.GenerateSmoothChunk(new ChunkCoord(x, y, 1, 2));
            if (chunk.SmoothTriangles is not { } words) continue;
            // Null when nothing has an open edge (only water, say).
            int start = chunk.SmoothSkirtStart ?? words.Length;
            Assert.Equal(0, start % SurfaceNets.WordsPerTriangle);
            for (int i = 0; i < words.Length; i += SurfaceNets.WordsPerTriangle)
                Assert.Equal(i >= start, (words[i + 3] & SurfaceNets.SkirtFlag) != 0);
            if (chunk.SmoothSkirtStart is not null) found++;
        }
        Assert.True(found > 0);
    }

    [Fact]
    public void TrianglesAreGroupedByTheMainAxisOfTheirNormal()
    {
        var words = new List<uint> { 5, 6 }; // something before: groups count from the first appended word
        var sea = new List<uint>();
        SurfaceNets.AddTopQuad(sea, 2, 16, 3, 9, 0);
        var (groups, skirtStart) = SurfaceNets.Build(Field(p => Vector3.Distance(p, new Vector3(7.5f, 8.2f, 6.9f)) - 6.1f),
            words, (_, _) => 1, skirts: true, top: sea.ToArray());
        Assert.True(groups.IsGrouped);
        Assert.Equal(2 + groups.Start(FaceGroups.Count) * 2, skirtStart);
        var triangles = Triangles(words.Skip(2).Take(skirtStart - 2).ToList());
        Assert.Equal(groups.Start(FaceGroups.Count), triangles.Count * 2);
        for (int group = 0; group < FaceGroups.Count; group++)
        {
            Assert.True(groups.Start(group + 1) > groups.Start(group)); // a ball faces every way
            for (int record = groups.Start(group); record < groups.Start(group + 1); record += 2)
            {
                var (a, b, c, _) = triangles[record / 2];
                Assert.Equal(group, SurfaceNets.GroupOf(Vector3.Cross(b - a, c - a)));
            }
        }
        // The sea quad is in the top group.
        Assert.Contains(triangles.Take(groups.Start(1) / 2), t => (t.Info & 0xFFFF) == 9);
    }

    [Fact]
    public void SkippedSmoothGroupsOnlyHoldTrianglesFacingAway()
    {
        // Random triangles with corners in -1..16, against cameras around the chunk: whatever SmoothVisibleMask
        // leaves out must face away from the camera.
        var random = new Random(7);
        float R(float low, float high) => low + (float)random.NextDouble() * (high - low);
        var triangles = new List<(Vector3 A, Vector3 B, Vector3 C, int Group)>();
        while (triangles.Count < 3000)
        {
            Vector3 a = new(R(-1, 16), R(-1, 16), R(-1, 16));
            Vector3 b = a + new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)), c = a + new Vector3(R(-1, 1), R(-1, 1), R(-1, 1));
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.Length() < 1e-3f || new[] { b, c }.Any(v => v.X is < -1 or > 16 || v.Y is < -1 or > 16 || v.Z is < -1 or > 16)) continue;
            triangles.Add((a, b, c, SurfaceNets.GroupOf(normal)));
        }
        int skipped = 0;
        for (int i = 0; i < 400; i++)
        {
            Vector3 camera = Vector3.Normalize(new Vector3(R(-1, 1), R(-1, 1), R(-1, 1))) * R(10, 400) + new Vector3(7.5f);
            int mask = FaceGroups.SmoothVisibleMask(camera);
            foreach (var (a, b, c, group) in triangles)
            {
                if ((mask >> group & 1) != 0) continue;
                skipped++;
                Vector3 normal = Vector3.Cross(b - a, c - a);
                foreach (var corner in new[] { a, b, c }) Assert.True(Vector3.Dot(normal, camera - corner) < 0);
            }
        }
        Assert.True(skipped > 0);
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

    // Hills between y 4 and 12 in world units (negative = solid below the surface).
    private static float Hills(Vector3 p) => p.Y - 8 - 3 * MathF.Sin(p.X * 0.37f + 1.3f) * MathF.Cos(p.Z * 0.29f) - 1.2f * MathF.Sin(p.X * 1.7f + p.Z * 1.1f);

    /// <summary>
    /// A level-1 parent over world [0, 32)³ (cells of 2) whose octants x &gt;= 16 are drawn by two level-0 children, as
    /// the octree does at a level border. Returns how many of a fan of slanted rays aimed at the hills around the
    /// border find no triangle, i.e. look through a crack.
    /// </summary>
    private static int RaysThroughLevelBorder(bool skirts)
    {
        var triangles = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        void Add(Vector3 origin, float scale, IEnumerable<(Vector3 A, Vector3 B, Vector3 C, uint Info)> chunk, int hiddenOctants)
        {
            foreach (var (a, b, c, info) in chunk)
                if ((hiddenOctants >> (int)((info >> 16) & 7) & 1) == 0)
                    triangles.Add((origin + a * scale, origin + b * scale, origin + c * scale));
        }
        List<uint> Build(Vector3 origin, float scale)
        {
            var words = new List<uint>();
            SurfaceNets.Build(Field(p => Hills(origin + p * scale)), words, (_, _) => 1, skirts);
            return words;
        }
        // Children replace the parent's octants 4 (x high, y low, z low) and 5 (z high).
        Add(Vector3.Zero, 2, Triangles(Build(Vector3.Zero, 2)), (1 << 4) | (1 << 5));
        Add(new Vector3(16, 0, 0), 1, Triangles(Build(new Vector3(16, 0, 0), 1)), 0);
        Add(new Vector3(16, 0, 16), 1, Triangles(Build(new Vector3(16, 0, 16), 1)), 0);

        int misses = 0;
        var directions = new[] { new Vector3(1, -0.6f, 0.2f), new Vector3(-1, -0.6f, -0.3f), new Vector3(0.3f, -0.5f, 1), new Vector3(0.1f, -1, 0.05f) };
        for (float x = 12; x <= 20; x += 0.125f)
        for (float z = 4; z <= 28; z += 0.5f)
            foreach (var direction in directions)
            {
                // Aim at the hills below (x, z) from 20 units back along the ray.
                var d = Vector3.Normalize(direction);
                var target = new Vector3(x, 8, z);
                var origin = target - d * 20;
                bool hit = false;
                foreach (var (a, b, c) in triangles)
                    if (Hits(origin, d, a, b, c)) { hit = true; break; }
                if (!hit) misses++;
            }
        return misses;
    }

    // Möller-Trumbore, both sides.
    private static bool Hits(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(direction, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-9f) return false;
        Vector3 t = origin - a;
        float u = Vector3.Dot(t, p) / det;
        if (u < -1e-4f || u > 1 + 1e-4f) return false;
        Vector3 q = Vector3.Cross(t, e1);
        float v = Vector3.Dot(direction, q) / det;
        return v >= -1e-4f && u + v <= 1 + 1e-4f && Vector3.Dot(e2, q) / det > 0;
    }

    [Fact]
    public void SkirtsCloseTheCracksBetweenLevels()
    {
        // Without skirts several percent of the rays look through cracks along the border (723 of 12,740 when written,
        // 445 once faces on the chunk's border went to the chunk holding their solid side). With them only a few rays
        // slip through the wedge between two strips at a corner (4 when written).
        int without = RaysThroughLevelBorder(skirts: false), with = RaysThroughLevelBorder(skirts: true);
        Assert.True(without > 300, $"{without} rays through cracks without skirts");
        Assert.True(with * 100 < without, $"{with} rays through cracks with skirts, {without} without");
    }

    [Fact]
    public void SkirtsHangFromTheOpenEdgesOnly()
    {
        // A ball inside one octant has no open edge: no skirt.
        var words = new List<uint>();
        SurfaceNets.Build(Field(p => Vector3.Distance(p, new Vector3(3.6f, 4.2f, 3.3f)) - 2.4f), words, (_, _) => 1, skirts: true);
        Assert.NotEmpty(words);
        Assert.DoesNotContain(Triangles(words), t => (t.Info & SurfaceNets.SkirtFlag) != 0);

        // A flat floor: strips along the chunk's faces and the planes between octants, sloping down and outward.
        words.Clear();
        SurfaceNets.Build(Field(p => p.Y - 3.5f), words, (_, _) => 1, skirts: true);
        var skirts = Triangles(words).Where(t => (t.Info & SurfaceNets.SkirtFlag) != 0).ToList();
        Assert.NotEmpty(skirts);
        static bool OnBorder(float v) => new[] { -0.5f, 7.5f, 15.5f }.Any(b => MathF.Abs(v - b) < 0.05f);
        Assert.All(skirts, t =>
        {
            var corners = new[] { t.A, t.B, t.C };
            Assert.All(corners, v => Assert.InRange(v.Y, 3.5f - SurfaceNets.SkirtDepth - 0.05f, 3.55f));
            // Facing up and out at 45 degrees, so they also fill gaps seen from above.
            Vector3 normal = Vector3.Normalize(Vector3.Cross(t.B - t.A, t.C - t.A));
            Assert.InRange(normal.Y, 0.65f, 0.76f);
            // The top corners lie on an octant border (x or z at -0.5, 7.5 or 15.5).
            Assert.Contains(corners, v => MathF.Abs(v.Y - 3.5f) < 0.05f && (OnBorder(v.X) || OnBorder(v.Z)));
            // And carry that side of their octant: -0.5 is the low side, 15.5 the high one, 7.5 the side facing the
            // other half.
            uint octant = (t.Info >> 16) & 7;
            var top = corners.Where(v => MathF.Abs(v.Y - 3.5f) < 0.05f).ToList();
            // A triangle with one top corner does not show along which axis its edge runs.
            foreach (var (axis, bit) in top.Count < 2 ? [] : new[] { (0, 4u), (2, 1u) })
            {
                float at = axis == 0 ? top[0].X : top[0].Z;
                if (!top.All(v => MathF.Abs((axis == 0 ? v.X : v.Z) - at) < 0.05f) || !OnBorder(at)) continue;
                bool high = (octant & bit) != 0;
                bool positive = at > 15 || (at > 7 && at < 8 && !high);
                Assert.NotEqual(0u, t.Info & SurfaceNets.SkirtSide(axis, positive));
            }
            Assert.NotEqual(0u, t.Info & (0x3Fu << 20));
        });
    }
}
