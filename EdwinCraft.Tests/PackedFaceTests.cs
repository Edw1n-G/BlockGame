using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

public class PackedFaceTests : EngineTestBase
{
    private sealed class FaceMesh(PackedFaceTests owner) : BaseMesher(owner.Provider, owner.Session.BlockRegistry)
    {
        public void Emit(int x, int y, int z, int face, ushort layer, byte a, byte b, byte c, byte d) =>
            AddFace(x, y, z, face, layer, a, b, c, d);
    }

    [Fact]
    public void FullLayerRangeAndAllAoCombinationsRoundTripInEightBytes()
    {
        foreach (ushort layer in new ushort[] { 0, 255, 256, 32768, 65535 })
        for (int face = 0; face < 6; face++)
        for (int ao = 0; ao < 256; ao++)
        {
            using var mesh = new FaceMesh(this);
            mesh.Emit(15, 0, 15, face, layer, (byte)(ao & 3), (byte)((ao >> 2) & 3),
                (byte)((ao >> 4) & 3), (byte)((ao >> 6) & 3));
            Assert.Equal(2, mesh.CpuFaces.Length);
            Assert.Equal(1u, mesh.FaceCount);
            Assert.Equal(0u, mesh.CpuFaces[0] >> 31);
            Assert.Equal((uint)ao, mesh.CpuFaces[1]);
            var vertices = PackedFaceDecoder.Vertices(mesh);
            for (int corner = 0; corner < 4; corner++)
            {
                Assert.Equal(layer, BitConverter.ToUInt16(vertices, corner * 16 + 12));
                Assert.Equal((ao >> (2 * corner)) & 3, vertices[corner * 16 + 14]);
            }
            uint[] expected = (ao & 3) + ((ao >> 4) & 3) > ((ao >> 2) & 3) + ((ao >> 6) & 3)
                ? [1, 2, 3, 1, 3, 0] : [0, 1, 2, 0, 2, 3];
            Assert.Equal(expected, PackedFaceDecoder.Indices(mesh));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UploadReturnsExactlyOneListAndInvalidatesBorrowedView(bool nonempty)
    {
        using var mesh = new FaceMesh(this);
        if (nonempty) mesh.Emit(0, 0, 0, 0, 0, 0, 0, 0, 0);
        mesh.UploadToGpu();
        mesh.UploadToGpu();
        // A mesh without faces took none.
        Assert.Equal(nonempty ? 1 : 0, Provider.FaceListPool.Count);
        Assert.Throws<InvalidOperationException>(() => { _ = mesh.CpuFaces.Length; });
        mesh.Dispose();
        Assert.Equal(nonempty ? 1 : 0, Provider.FaceListPool.Count);
    }
}
