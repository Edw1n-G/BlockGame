using MeshDecoder = EdwinCraft.Benchmarks.Workloads.PackedFaceDecoder;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Tests;

public class PackedFaceGoldenTests : EngineTestBase
{
    private const ushort RecordedStoneLayer = 4;

    [Fact]
    public void FixedSeedGeometryMatchesOriginalIndexedMeshes()
    {
        foreach (int seed in new[] { 1, 42 })
        foreach (byte lod in new byte[] { 0, 1, 2 })
        {
            var origin = new ChunkCoord(-2, 3, -1, lod);
            var random = new Random(seed);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                var blocks = new ushort[ChunkData.BlockCount];
                for (int i = 0; i < blocks.Length; i++)
                    blocks[i] = random.Next(4) == 0 ? Stone : (ushort)0;
                AddChunk(new(origin.X + dx, origin.Y + dy, origin.Z + dz, lod), blocks);
            }
            using var mesh = CreateMesher(lod, origin, Provider.Chunkdata[origin]);
            var vertices = MeshDecoder.Vertices(mesh);
            // The fixtures were recorded when stone's texture was layer 4. Layers follow texture file names, so a new
            // texture can move stone's layer: compare against the recorded number so content additions never break this test.
            ushort stoneLayer = Session.BlockRegistry.Get(Stone, 0);
            for (int v = 0; v < vertices.Length; v += 16)
                if (System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(vertices.AsSpan(v + 12)) == stoneLayer)
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(vertices.AsSpan(v + 12), RecordedStoneLayer);
            var indices = MeshDecoder.Indices(mesh);
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            {
                writer.Write(vertices.Length);
                writer.Write(vertices);
                writer.Write(indices.Length);
                foreach (uint index in indices) writer.Write(index);
            }
            var path = Path.Combine(AppContext.BaseDirectory, "Golden", $"mesh-{seed}-lod{lod}.bin");
            Assert.Equal(File.ReadAllBytes(path), stream.ToArray());
        }
    }
}
