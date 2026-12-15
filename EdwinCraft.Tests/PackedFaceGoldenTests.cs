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
            var path = Path.Combine(AppContext.BaseDirectory, "Golden", $"mesh-{seed}-lod{lod}.bin");
            using var reader = new BinaryReader(File.OpenRead(path));
            var goldenVertices = reader.ReadBytes(reader.ReadInt32());
            var goldenIndices = new uint[reader.ReadInt32()];
            for (int i = 0; i < goldenIndices.Length; i++) goldenIndices[i] = reader.ReadUInt32();
            Assert.Equal(Quads(goldenVertices, goldenIndices), Quads(vertices, indices));
        }
    }

    // One string per quad: its four vertices and its six indices relative to them. Sorted, because the fixtures were
    // recorded in block order and meshes are now grouped by direction; every quad must still match exactly.
    private static string[] Quads(byte[] vertices, uint[] indices)
    {
        Assert.Equal(vertices.Length / 64 * 6, indices.Length);
        return Enumerable.Range(0, vertices.Length / 64)
            .Select(q => Convert.ToHexString(vertices, q * 64, 64) + ":" + string.Join(',', indices[(q * 6)..(q * 6 + 6)].Select(i => i - (uint)(q * 4))))
            .Order(StringComparer.Ordinal).ToArray();
    }
}
