using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using System.Buffers.Binary;
using System.Numerics;

namespace EdwinCraft.Tests;

public class WorkloadTests
{
    [Theory]
    [InlineData("positive")]
    [InlineData("negative")]
    [InlineData("mixed")]
    [InlineData("missing")]
    public void WorldBlockReadWorkloadMatchesIndependentOracle(string scenario)
    {
        using var fixture = new BlockAccessWorkload(scenario);
        var first = fixture.Validate();
        Assert.Equal(BlockAccessWorkload.ReadCount, first.Length);
        Assert.Equal(fixture.ExpectedSum, fixture.ReadBatch());
        Assert.Equal(first, fixture.Validate());
        Assert.Equal(scenario == "missing", first.All(value => value == 0));
    }

    public static IEnumerable<object[]> MeshCases => WorkloadCatalog.MeshCases.Select(x => new object[] { x });
    public static IEnumerable<object[]> TerrainCases => WorkloadCatalog.TerrainCases.Select(x => new object[] { x });
    public static IEnumerable<object[]> SelectionCases => WorkloadCatalog.SelectionCases.Select(x => new object[] { x });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CoarseBenchmarkFixturesUseMatchingNeighborsAndReturnBuffers(int lod)
    {
        using var environment = new WorkloadEnvironment();
        foreach (string scenario in WorkloadCatalog.MeshCases)
        {
            using var fixture = new MeshWorkload(scenario, environment.Registry, (byte)lod);
            Assert.All(fixture.Provider.Chunkdata.Keys, coord => Assert.Equal(lod, (int)coord.LodLevel));
            using (var mesh = fixture.Build())
            {
                Assert.Equal(lod == 1 ? typeof(EdwinCraft.Core.Terrain.Meshing.Lod1Mesher) :
                    typeof(EdwinCraft.Core.Terrain.Meshing.Lod2Mesher), mesh.GetType());
                var indices = MeshWorkload.Indices(mesh);
                if (scenario == "frozen-terrain") Assert.False(indices.IsEmpty);
                else
                {
                    int faces = scenario switch { "floor" => 1024, "checkerboard" => 12288, "exposed-solid" => 1536, _ => 0 };
                    Assert.Equal(faces * 6, indices.Length);
                    Assert.Equal(faces * 64, MeshWorkload.Vertices(mesh).Length);
                }
            }
            fixture.ValidateRetainedState();
        }
    }

    [Theory]
    [MemberData(nameof(MeshCases))]
    public void MeshFixturesHaveExpectedGeometryAndStablePools(string id)
    {
        using var env = new WorkloadEnvironment();
        using var fixture = new MeshWorkload(id, env.Registry);
        string before = fixture.Fingerprint();
        string? meshHash = null;
        for (int run = 0; run < 12; run++)
        {
            using (var mesh = fixture.Build())
            {
                var vertices = MeshWorkload.Vertices(mesh); var indices = MeshWorkload.Indices(mesh);
                int? faces = id switch { "null-air" or "allocated-air" or "occluded-solid" => 0,
                    "exposed-solid" => 1536, "floor" => 1024, "checkerboard" => 12288, _ => null };
                if (faces is { } count) { Assert.Equal(count * 4 * 16, vertices.Length); Assert.Equal(count * 6, indices.Length); }
                else Assert.True(indices.Length > 0, "Frozen terrain must produce geometry");
                Assert.Equal(0, vertices.Length % 64); Assert.Equal(vertices.Length / 64 * 6, indices.Length);
                foreach (uint index in indices) Assert.True(index < vertices.Length / 16);
                for (int i = 0; i < vertices.Length; i += 16)
                {
                    var p = Position(vertices, i / 16);
                    Assert.InRange(p.X, 0, 16); Assert.InRange(p.Y, 0, 16); Assert.InRange(p.Z, 0, 16);
                    Assert.InRange(vertices[i + 14], (byte)0, (byte)3);
                    Assert.Equal(0, vertices[i + 15]);
                }
                string hash = WorkloadEnvironment.Hash(vertices) + WorkloadEnvironment.Hash(System.Runtime.InteropServices.MemoryMarshal.AsBytes(indices));
                meshHash ??= hash; Assert.Equal(meshHash, hash);
            }
            fixture.ValidateRetainedState();
        }
        Assert.Equal(before, fixture.Fingerprint());
    }

    [Fact]
    public void IsolatedBlockHasOutwardTrianglesFaceMaterialsAndNoAo()
    {
        using var env = new WorkloadEnvironment();
        using var f = new MeshWorkload("allocated-air", env.Registry);
        ushort grass = env.Registry.GetBlockId("core:grass");
        f.Data.SetBlock(8, 8, 8, grass);
        using var m = f.Build(); var v = MeshWorkload.Vertices(m); var indices = MeshWorkload.Indices(m);
        Assert.Equal(24 * 16, v.Length); Assert.Equal(36, indices.Length);
        Vector3[] normals = [Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitX];
        for (int face = 0; face < 6; face++)
        {
            for (int i = 0; i < 4; i++)
            {
                int offset = (face * 4 + i) * 16;
                Assert.Equal(env.Registry.Get(grass, face), BinaryPrimitives.ReadUInt16LittleEndian(v.Slice(offset + 12, 2)));
                Assert.Equal(0, v[offset + 14]);
            }
            for (int tri = 0; tri < 2; tri++)
            {
                int start = face * 6 + tri * 3;
                var a = Position(v, (int)indices[start]); var b = Position(v, (int)indices[start + 1]); var c = Position(v, (int)indices[start + 2]);
                Assert.True(Vector3.Dot(Vector3.Cross(b - a, c - a), normals[face]) > 0);
            }
        }
    }

    [Theory]
    [InlineData(true, 8, 8, 8)]
    [InlineData(false, 8, 8, 8)]
    [InlineData(true, 0, 15, 0)]
    [InlineData(false, 0, 15, 0)]
    [InlineData(true, 15, 15, 0)]
    [InlineData(false, 15, 15, 0)]
    [InlineData(true, 0, 15, 15)]
    [InlineData(false, 0, 15, 15)]
    [InlineData(true, 15, 15, 15)]
    [InlineData(false, 15, 15, 15)]
    public void TopAoAndDiagonalFollowKnownOccluders(bool leftFront, int x, int y, int z)
    {
        using var env = new WorkloadEnvironment(); using var f = new MeshWorkload("allocated-air", env.Registry);
        ushort stone = env.Registry.GetBlockId("core:stone");
        void SetWorldBlock(int wx, int wy, int wz)
        {
            var coord = ChunkData.WorldToChunkCoord(wx, wy, wz);
            var (lx, ly, lz) = ChunkData.WorldToLocal(wx, wy, wz);
            var chunk = f.Provider.Chunkdata[coord];
            if (chunk.Blocks is null)
                f.Provider.Chunkdata[coord] = chunk = new ChunkData(coord, new ushort[4096]);
            chunk.SetBlock(lx, ly, lz, stone);
        }
        SetWorldBlock(x, y, z);
        SetWorldBlock(x + (leftFront ? -1 : 1), y + 1, z);
        SetWorldBlock(x, y + 1, z + 1);
        using var m = f.Build(); var v = MeshWorkload.Vertices(m); var indices = MeshWorkload.Indices(m);
        int quad = -1;
        for (int i = 0; i < v.Length / 16; i += 4)
            if (Position(v, i) == new Vector3(x, y + 1, z + 1) && Position(v, i + 2) == new Vector3(x + 1, y + 1, z)) { quad = i; break; }
        Assert.True(quad >= 0);
        byte[] ao = leftFront ? [3, 1, 0, 1] : [1, 3, 1, 0];
        for (int i = 0; i < 4; i++) Assert.Equal(ao[i], v[(quad + i) * 16 + 14]);
        uint[] expected = leftFront ? [1, 2, 3, 1, 3, 0] : [0, 1, 2, 0, 2, 3];
        for (int i = 0; i < 6; i++) Assert.Equal((uint)quad + expected[i], indices[quad / 4 * 6 + i]);
    }

    [Theory]
    [InlineData("floor")]
    [InlineData("checkerboard")]
    public void MeshOutputSurvivesDirtyUndersizedPooledBuffers(string scenario)
    {
        using var env = new WorkloadEnvironment();
        using var fixture = new MeshWorkload(scenario, env.Registry);
        byte[] expectedVertices;
        uint[] expectedIndices;
        using (var mesh = fixture.Build())
        {
            expectedVertices = MeshWorkload.Vertices(mesh).ToArray();
            expectedIndices = MeshWorkload.Indices(mesh).ToArray();
        }

        Assert.True(fixture.Provider.VertexListPool.TryDequeue(out var vertices));
        Assert.True(fixture.Provider.IndexListPool.TryDequeue(out var indices));
        vertices.Clear();
        vertices.Capacity = 17; // Force growth, including a partial vertex's worth of stale data.
        vertices.AddRange(Enumerable.Repeat((byte)255, 17));
        indices.Clear();
        indices.Capacity = 1;
        indices.Add(uint.MaxValue);
        fixture.Provider.VertexListPool.Enqueue(vertices);
        fixture.Provider.IndexListPool.Enqueue(indices);

        using (var mesh = fixture.Build())
        {
            Assert.Equal(expectedVertices, MeshWorkload.Vertices(mesh).ToArray());
            Assert.Equal(expectedIndices, MeshWorkload.Indices(mesh).ToArray());
        }
        fixture.ValidateRetainedState();
    }

    [Fact]
    public void BorrowedViewsCannotReadReturnedPoolBuffers()
    {
        using var env = new WorkloadEnvironment(); using var f = new MeshWorkload("floor", env.Registry);
        var mesh = f.Build(); mesh.Dispose(); mesh.Dispose();
        Assert.Throws<InvalidOperationException>(() => MeshWorkload.Summary(mesh)); f.ValidateRetainedState();
    }

    [Theory]
    [MemberData(nameof(TerrainCases))]
    public void TerrainFixtureClassificationIsRealAndRepeatable(string id)
    {
        var t = WorkloadCatalog.Terrain(id); using var env = new WorkloadEnvironment(t.Seed);
        var a = env.Generator.GenerateChunk(t.Coord); var b = env.Generator.GenerateChunk(t.Coord);
        Assert.Equal(a.Blocks, b.Blocks); Assert.Equal(t.Coord, a.Coord);
        int count = a.Blocks?.Count(x => x != 0) ?? 0;
        switch (t.Kind)
        {
            case "outside": Assert.Null(a.Blocks); break;
            case "air": Assert.True(a.IsEmpty()); Assert.Equal(0, count); break;
            case "solid": Assert.Equal(4096, count); break;
            case "surface": Assert.InRange(count, 1, 4095); Assert.Contains(env.Registry.GetBlockId("core:grass"), a.Blocks!); break;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    public void NoiseGridHasExpectedShapeFiniteValuesAndRepeatability(int seed)
    {
        using var env = new WorkloadEnvironment(seed);
        var n = WorkloadCatalog.Noise($"grid-s{seed}");
        var a = env.Noise.GetNoiseValues(n.X, n.Y, n.Z, 16, 17, 16, 1);
        Assert.Equal(4352, a.Length); Assert.All(a, value => Assert.True(float.IsFinite(value)));
        Assert.True(a.Distinct().Count() > 1);
        Assert.Equal(a, env.Noise.GetNoiseValues(n.X, n.Y, n.Z, 16, 17, 16, 1));
    }

    [Theory]
    [MemberData(nameof(SelectionCases))]
    public void SelectionMatchesIndependentIntegerEllipsoid(string id)
    {
        var (c, h, v) = WorkloadCatalog.Selection(id); var expected = new HashSet<ChunkCoord>();
        // Integer inequality, independent of the floating-point implementation's normalization.
        for (int x = -h; x <= h; x++) for (int y = -v; y <= v; y++) for (int z = -h; z <= h; z++)
            if ((long)(x*x + z*z) * Math.Max(1, v*v) + (long)y*y * Math.Max(1, h*h) <= (long)Math.Max(1,h*h) * Math.Max(1,v*v))
                expected.Add(new ChunkCoord(c.X+x,c.Y+y,c.Z+z,0));
        Assert.True(expected.SetEquals(WorkloadCatalog.Select(c,h,v)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(42, 2)]
    [InlineData(1, 4)]
    [InlineData(42, 0)]
    public void NoiseFillsReusedBufferWithoutTouchingGuards(int seed, int step)
    {
        using var env = new WorkloadEnvironment(seed);
        const int count = 16 * 17 * 16;
        var buffer = new float[count + 2];
        Array.Fill(buffer, float.NaN);
        buffer[0] = 12345;
        buffer[^1] = -12345;
        var expected = env.Noise.GetNoiseValues(-16, -928, 32, 16, 17, 16, step);

        env.Noise.FillNoiseValues(buffer.AsSpan(1, count), -16, -928, 32, 16, 17, 16, step);

        Assert.Equal(expected, buffer.AsSpan(1, count).ToArray());
        Assert.All(buffer, value => Assert.True(float.IsFinite(value)));
        Assert.Equal(12345f, buffer[0]);
        Assert.Equal(-12345f, buffer[^1]);
    }

    [Fact]
    public void NoiseRejectsShortBufferBeforeNativeWrite()
    {
        using var env = new WorkloadEnvironment();
        var buffer = new float[16 * 17 * 16 - 1];
        Array.Fill(buffer, 12345f);
        Assert.Throws<ArgumentException>(() =>
            env.Noise.FillNoiseValues(buffer, 0, 0, 0, 16, 17, 16));
        Assert.All(buffer, value => Assert.Equal(12345f, value));
    }

    private static Vector3 Position(ReadOnlySpan<byte> bytes, int vertex) => new(
        BitConverter.ToSingle(bytes.Slice(vertex * 16, 4)), BitConverter.ToSingle(bytes.Slice(vertex * 16 + 4, 4)), BitConverter.ToSingle(bytes.Slice(vertex * 16 + 8, 4)));
}
