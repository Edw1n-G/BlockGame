using MeshDecoder = EdwinCraft.Benchmarks.Workloads.PackedFaceDecoder;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Tests;

/// <summary>
/// Meshing is pure CPU work (packed face lists), so it runs without a graphics card. The tests only use the
/// public surface of the meshers (<c>IsEmpty</c>, <c>ChunkPosition</c>, <c>Dispose</c>).
/// </summary>
public class MesherTests : EngineTestBase
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void UploadAfterDisposeCannotConsumeReturnedBuffers(int lod)
    {
        var coord = new ChunkCoord(0, 0, 0, (byte)lod);
        var mesh = CreateMesher(lod, coord, new ChunkData(coord, FloorBlocks()));
        mesh.Dispose();
        using var next = CreateMesher(lod, coord, new ChunkData(coord, FloorBlocks()));
        var vertices = MeshDecoder.Vertices(next);
        var indices = MeshDecoder.Indices(next);
        Assert.Throws<ObjectDisposedException>(() => mesh.UploadToGpu());
        Assert.Equal(vertices, MeshDecoder.Vertices(next));
        Assert.Equal(indices, MeshDecoder.Indices(next));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CoarseLodVertexLayoutHasZeroAoAndPadding(int lod)
    {
        var coord = new ChunkCoord(0, 0, 0, (byte)lod);
        using var mesh = CreateMesher(lod, coord, new ChunkData(coord, FloorBlocks()));
        var vertices = MeshDecoder.Vertices(mesh).AsSpan();
        Assert.NotEqual(0, vertices.Length);
        Assert.Equal(0, vertices.Length % 16);
        for (int offset = 0; offset < vertices.Length; offset += 16)
        {
            Assert.Equal(0, vertices[offset + 14]);
            Assert.Equal(0, vertices[offset + 15]);
        }
    }
    // ---------- Output ----------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AirChunk_ProducesAnEmptyMesh(int lod)
    {
        var coord = new ChunkCoord(0, 0, 0, (byte)lod);

        using var mesher = CreateMesher(lod, coord, new ChunkData(coord));

        Assert.True(mesher.IsEmpty);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ChunkWithAnExposedSurface_ProducesAMesh(int lod)
    {
        var coord = new ChunkCoord(0, 0, 0, (byte)lod);
        var chunk = new ChunkData(coord, FloorBlocks()); // solid lower half, air above

        using var mesher = CreateMesher(lod, coord, chunk);

        Assert.False(mesher.IsEmpty);
    }

    [Fact]
    public void SolidChunk_SurroundedBySolidChunks_HasNoVisibleFaces()
    {
        var center = new ChunkCoord(0, 0, 0, 0);
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            AddChunk(new ChunkCoord(x, y, z, 0), SolidBlocks());
        }

        using var mesher = CreateMesher(0, center, Provider.Chunkdata[center]);

        Assert.True(mesher.IsEmpty, "Faces between touching solid chunks must be culled.");
    }

    [Fact]
    public void Meshing_DoesNotModifyTheBlockData()
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        ushort[] blocks = FloorBlocks();
        ushort[] copy = (ushort[])blocks.Clone();
        var chunk = new ChunkData(coord, blocks);

        using var mesher = CreateMesher(0, coord, chunk);

        Assert.Equal(copy, chunk.Blocks);
        Assert.False(chunk.IsDirty);
    }

    // ---------- ChunkPosition ----------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Mesher_RemembersItsChunkPosition(int lod)
    {
        var coord = new ChunkCoord(3, -2, 5, (byte)lod);
        var chunk = new ChunkData(coord, FloorBlocks());

        using var mesher = CreateMesher(lod, coord, chunk);

        Assert.Equal(coord, mesher.ChunkPosition);
    }

    [Fact]
    public void Lod0_AirChunk_StillRemembersItsChunkPosition()
    {
        var coord = new ChunkCoord(3, -2, 5, 0);

        using var mesher = CreateMesher(0, coord, new ChunkData(coord));

        Assert.Equal(coord, mesher.ChunkPosition);
    }

    [Fact]
    public void Lod1_AirChunk_StillRemembersItsChunkPosition()
    {
        var coord = new ChunkCoord(3, -2, 5, 1);

        using var mesher = CreateMesher(1, coord, new ChunkData(coord));

        Assert.Equal(coord, mesher.ChunkPosition);
    }

    [Fact]
    public void Lod2_AirChunk_StillRemembersItsChunkPosition()
    {
        var coord = new ChunkCoord(3, -2, 5, 2);

        using var mesher = CreateMesher(2, coord, new ChunkData(coord));

        Assert.Equal(coord, mesher.ChunkPosition);
    }

    // ---------- Pooling ----------

    [Fact]
    public void Dispose_ReturnsTheListsToThePool()
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        Assert.Empty(Provider.FaceListPool);

        var mesher = CreateMesher(0, coord, new ChunkData(coord, FloorBlocks()));
        mesher.Dispose();

        Assert.Single(Provider.FaceListPool);
    }

    [Fact]
    public void AnEmptyMeshNeedsNoList()
    {
        CreateMesher(0, default, new ChunkData(default)).Dispose();
        Assert.Empty(Provider.FaceListPool);
    }

    [Fact]
    public void Dispose_Twice_DoesNotPoolTheListsTwice()
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        var mesher = CreateMesher(0, coord, new ChunkData(coord, FloorBlocks()));

        mesher.Dispose();
        mesher.Dispose();

        Assert.Single(Provider.FaceListPool);
    }

    [Fact]
    public void NewMesher_ReusesPooledLists()
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        CreateMesher(0, coord, new ChunkData(coord, FloorBlocks())).Dispose();
        Assert.Single(Provider.FaceListPool);

        using var second = CreateMesher(0, coord, new ChunkData(coord, FloorBlocks()));

        Assert.Empty(Provider.FaceListPool); // taken from the pool instead of allocating
    }
}
