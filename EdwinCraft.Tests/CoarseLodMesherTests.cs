using MeshDecoder = EdwinCraft.Benchmarks.Workloads.PackedFaceDecoder;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;
using System.Buffers.Binary;
using System.Numerics;

namespace EdwinCraft.Tests;

public class CoarseLodMesherTests : EngineTestBase
{
    private static readonly Vector3[] FaceNormals =
        [Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitX];

    [Theory]
    [InlineData(1, 7, 8, 9)]
    [InlineData(2, 7, 8, 9)]
    [InlineData(1, 0, 0, 0)]
    [InlineData(2, 0, 0, 0)]
    [InlineData(1, 15, 15, 15)]
    [InlineData(2, 15, 15, 15)]
    [InlineData(3, 7, 8, 9)]
    [InlineData(4, 15, 0, 15)]
    public void SingleBlockProducesSixOutwardQuadsWithCorrectTextureLayers(int lod, int x, int y, int z)
    {
        var coord = new ChunkCoord(-3, 2, -5, (byte)lod);
        ushort grass = Session.BlockRegistry.GetBlockId("core:grass");
        ushort[] blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex(x, y, z)] = grass;
        using var mesh = CreateMesher(lod, coord, new ChunkData(coord, blocks));
        var vertices = MeshDecoder.Vertices(mesh).AsSpan();
        var indices = MeshDecoder.Indices(mesh).AsSpan();
        var origin = new Vector3(x, y, z);

        Assert.Equal(6 * 4 * 16, vertices.Length);
        Assert.Equal(6 * 6, indices.Length);
        for (int quad = 0; quad < 6; quad++)
        {
            int face = FaceGroups.StorageOrder[quad];
            Vector3 normal = FaceNormals[face];
            var corners = new HashSet<Vector3>();
            for (int corner = 0; corner < 4; corner++)
            {
                int vertex = quad * 4 + corner;
                Vector3 point = Position(vertices, vertex);
                corners.Add(point);
                Assert.True(point.X == x || point.X == x + 1);
                Assert.True(point.Y == y || point.Y == y + 1);
                Assert.True(point.Z == z || point.Z == z + 1);
                float plane = Vector3.Dot(origin, normal) + (normal.X + normal.Y + normal.Z > 0 ? 1 : 0);
                Assert.Equal(plane, Vector3.Dot(point, normal));
                Assert.Equal(Session.BlockRegistry.Get(grass, face), BinaryPrimitives.ReadUInt16LittleEndian(vertices.Slice(vertex * 16 + 12, 2)));
                Assert.Equal(0, vertices[vertex * 16 + 14]);
                Assert.Equal(0, vertices[vertex * 16 + 15]);
            }
            Assert.Equal(4, corners.Count);
            uint start = (uint)(quad * 4);
            Assert.Equal(new uint[] { start, start + 1, start + 2, start, start + 2, start + 3 }, indices.Slice(quad * 6, 6).ToArray());
            for (int triangle = 0; triangle < 2; triangle++)
            {
                int offset = quad * 6 + triangle * 3;
                Vector3 a = Position(vertices, (int)indices[offset]);
                Vector3 b = Position(vertices, (int)indices[offset + 1]);
                Vector3 c = Position(vertices, (int)indices[offset + 2]);
                Assert.Equal(normal, Vector3.Cross(b - a, c - a));
            }
        }
        Assert.Same(blocks, mesh.SourceChunkData!.Blocks);
        Assert.Equal(grass, blocks[ChunkData.ToIndex(x, y, z)]);
        Assert.Equal(1, blocks.Count(block => block != 0));
    }

    public static IEnumerable<object[]> BoundaryCases()
    {
        foreach (int lod in new[] { 1, 2 })
        for (int face = 0; face < 6; face++)
        foreach (bool matchingVoxel in new[] { true, false })
            yield return [lod, face, matchingVoxel];
    }

    [Theory]
    [MemberData(nameof(BoundaryCases))]
    public void BoundaryFaceIsCulledOnlyByTheMatchingNeighborVoxel(int lod, int face, bool matchingVoxel)
    {
        var coord = new ChunkCoord(-3, 2, -5, (byte)lod);
        Vector3 normal = FaceNormals[face];
        Vector3 local = new(7, 8, 9);
        if (normal.X != 0) local.X = normal.X > 0 ? 15 : 0;
        if (normal.Y != 0) local.Y = normal.Y > 0 ? 15 : 0;
        if (normal.Z != 0) local.Z = normal.Z > 0 ? 15 : 0;
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex((int)local.X, (int)local.Y, (int)local.Z)] = Stone;

        var neighborCoord = new ChunkCoord(coord.X + (int)normal.X, coord.Y + (int)normal.Y, coord.Z + (int)normal.Z, (byte)lod);
        Vector3 neighborLocal = local - normal * 15;
        if (!matchingVoxel) neighborLocal += normal.X == 0 ? Vector3.UnitX : Vector3.UnitY;
        var neighborBlocks = new ushort[ChunkData.BlockCount];
        neighborBlocks[ChunkData.ToIndex((int)neighborLocal.X, (int)neighborLocal.Y, (int)neighborLocal.Z)] = Stone;
        AddChunk(neighborCoord, neighborBlocks);

        using var mesh = CreateMesher(lod, coord, new ChunkData(coord, blocks));
        Assert.Equal((matchingVoxel ? 5 : 6) * 6, MeshDecoder.Indices(mesh).AsSpan().Length);
        var vertices = MeshDecoder.Vertices(mesh).AsSpan();
        bool hasBoundaryFace = false;
        for (int vertex = 0; vertex < vertices.Length / 16; vertex += 4)
        {
            Vector3 a = Position(vertices, vertex);
            Vector3 b = Position(vertices, vertex + 1);
            Vector3 c = Position(vertices, vertex + 2);
            hasBoundaryFace |= Vector3.Cross(b - a, c - a) == normal;
        }
        Assert.Equal(!matchingVoxel, hasBoundaryFace);
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(2, 2, 0)]
    [InlineData(1, 0, 1536)]
    [InlineData(1, 2, 1536)]
    [InlineData(2, 0, 1536)]
    [InlineData(2, 1, 1536)]
    public void SolidNeighborsOccludeOnlyChunksAtTheSameLod(int lod, int neighborLod, int expectedFaces)
    {
        var coord = new ChunkCoord(-3, 2, -5, (byte)lod);
        foreach (Vector3 normal in FaceNormals)
            AddChunk(new ChunkCoord(coord.X + (int)normal.X, coord.Y + (int)normal.Y, coord.Z + (int)normal.Z, (byte)neighborLod), SolidBlocks());

        using var mesh = CreateMesher(lod, coord, new ChunkData(coord, SolidBlocks()));
        Assert.Equal(expectedFaces * 4 * 16, MeshDecoder.Vertices(mesh).AsSpan().Length);
        Assert.Equal(expectedFaces * 6, MeshDecoder.Indices(mesh).AsSpan().Length);
        Assert.Equal(expectedFaces == 0, mesh.IsEmpty);
    }

    [Theory]
    [InlineData(1, 3, -2, 5)]
    [InlineData(2, -3, 2, -5)]
    public void ModelScalesLocalCoordinatesAndTranslatesToTheLodGrid(int lod, int x, int y, int z)
    {
        var coord = new ChunkCoord(x, y, z, (byte)lod);
        using var mesh = CreateMesher(lod, coord, new ChunkData(coord, FloorBlocks()));
        int scale = 1 << lod;
        Vector3 worldOrigin = new Vector3(x, y, z) * 16 * scale;
        Assert.Equal(worldOrigin, Vector3.Transform(Vector3.Zero, mesh.Model));
        Assert.Equal(worldOrigin + new Vector3(16 * scale), Vector3.Transform(new Vector3(16), mesh.Model));
        Assert.Equal(worldOrigin + new Vector3(2, 4, 8) * scale, Vector3.Transform(new Vector3(2, 4, 8), mesh.Model));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void DirtyPooledBuffersAreClearedAndTheirCapacityIsPreserved(int lod)
    {
        var coord = new ChunkCoord(0, 0, 0, (byte)lod);
        var data = new ChunkData(coord, FloorBlocks());
        byte[] expectedVertices;
        uint[] expectedIndices;
        using (var mesh = CreateMesher(lod, coord, data))
        {
            expectedVertices = MeshDecoder.Vertices(mesh);
            expectedIndices = MeshDecoder.Indices(mesh);
        }
        Assert.True(Provider.FaceListPool.TryDequeue(out var vertices));
        vertices.Capacity = 500_000;
        vertices.AddRange(Enumerable.Repeat(uint.MaxValue, 17));
        Provider.FaceListPool.Enqueue(vertices);

        using (var mesh = CreateMesher(lod, coord, data))
        {
            Assert.Equal(expectedVertices, MeshDecoder.Vertices(mesh));
            Assert.Equal(expectedIndices, MeshDecoder.Indices(mesh));
        }
        Assert.Same(vertices, Assert.Single(Provider.FaceListPool));
        Assert.Empty(vertices);
        Assert.Equal(500_000, vertices.Capacity);
    }

    [Fact]
    public void GeneratedFarChunksGetSkirtsAtTheirFacesAndOctantBorders()
    {
        // A stone floor at y 0..3 with a step up at x >= 8 (y 0..5), meshed alone from its border cells as the
        // generator delivers far chunks.
        static bool Solid(int x, int y, int z) => y <= (x >= 8 ? 5 : 3);
        var coord = new ChunkCoord(0, 0, 0, 1);
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            if (Solid(x, y, z)) blocks[ChunkData.ToIndex(x, y, z)] = Stone;
        var cells = new ushort[RowMasks.Size * RowMasks.Size * RowMasks.Size];
        for (int x = -1; x <= 16; x++) for (int y = -1; y <= 16; y++) for (int z = -1; z <= 16; z++)
            cells[((x + 1) * RowMasks.Size + y + 1) * RowMasks.Size + z + 1] = Solid(x, y, z) ? Stone : (ushort)0;
        var air = new uint[RowMasks.Length];
        RowMasks.BuildAir(cells, air);
        using var mesh = CreateMesher(1, coord, ChunkData.Far(coord, blocks, air, uniform: false));

        var sides = new List<(Vector3 Normal, Vector3 Center)>();
        var vertices = MeshDecoder.Vertices(mesh).AsSpan();
        for (int vertex = 0; vertex < vertices.Length / 16; vertex += 4)
        {
            Vector3 a = Position(vertices, vertex), b = Position(vertices, vertex + 1), c = Position(vertices, vertex + 2), d = Position(vertices, vertex + 3);
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.Y == 0) sides.Add((normal, (a + b + c + d) / 4));
        }
        // The step's real face (-X at x 8, y 4..5) plus skirts: the top cells of each column at x = 0, 7, 8, 15 and
        // z = 0, 7, 8, 15 facing out of their octant, but never down the side the step already shows.
        Assert.Equal(32, sides.Count(s => s.Normal == -Vector3.UnitX && s.Center.X == 8 && s.Center.Y > 4));
        Assert.Equal(16, sides.Count(s => s.Normal == -Vector3.UnitX && s.Center.X == 0));
        Assert.Equal(16, sides.Count(s => s.Normal == Vector3.UnitX && s.Center.X == 8 && s.Center.Y == 3.5f));
        Assert.Equal(16, sides.Count(s => s.Normal == Vector3.UnitX && s.Center.X == 16 && s.Center.Y == 5.5f));
        foreach (float z in new[] { 0f, 8f })
            Assert.Equal(16, sides.Count(s => s.Normal == -Vector3.UnitZ && s.Center.Z == z));
        foreach (float z in new[] { 8f, 16f })
            Assert.Equal(16, sides.Count(s => s.Normal == Vector3.UnitZ && s.Center.Z == z));
        Assert.Equal(32 + 16 * 7, sides.Count);
    }

    private static Vector3 Position(ReadOnlySpan<byte> vertices, int vertex)
    {
        var data = vertices.Slice(vertex * 16, 12);
        return new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data),
            BinaryPrimitives.ReadSingleLittleEndian(data[4..]), BinaryPrimitives.ReadSingleLittleEndian(data[8..]));
    }
}
