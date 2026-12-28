using System.Buffers.Binary;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Benchmarks.Workloads;

/// <summary>Expands faces only for correctness checks, outside measured meshing operations.</summary>
public static class PackedFaceDecoder
{
    private static readonly (int X, int Y, int Z)[] Corners =
    [
        (0,1,1), (1,1,1), (1,1,0), (0,1,0),
        (0,0,0), (1,0,0), (1,0,1), (0,0,1),
        (0,0,1), (1,0,1), (1,1,1), (0,1,1),
        (1,0,0), (0,0,0), (0,1,0), (1,1,0),
        (0,0,0), (0,0,1), (0,1,1), (0,1,0),
        (1,0,1), (1,0,0), (1,1,0), (1,1,1)
    ];

    /// <summary>The faces of a mesh, two words each; far ones have no light, so their second word is 0.</summary>
    public static uint[] Faces(BaseMesher mesh)
    {
        if (mesh.Format != MeshFormat.FarFaces) return mesh.CpuFaces.ToArray();
        var faces = new uint[mesh.CpuFaces.Length * 2];
        for (int i = 0; i < mesh.CpuFaces.Length; i++) faces[i * 2] = mesh.CpuFaces[i];
        return faces;
    }

    public static byte[] Vertices(BaseMesher mesh)
    {
        var faces = Faces(mesh);
        var vertices = new byte[faces.Length / 2 * 64];
        for (int i = 0; i < faces.Length; i += 2)
        {
            uint word = faces[i];
            int face = (int)((word >> 12) & 7);
            for (int corner = 0; corner < 4; corner++)
            {
                var offset = Corners[face * 4 + corner];
                var vertex = vertices.AsSpan(i / 2 * 64 + corner * 16, 16);
                BinaryPrimitives.WriteSingleLittleEndian(vertex, (word & 15) + offset.X);
                BinaryPrimitives.WriteSingleLittleEndian(vertex[4..], ((word >> 4) & 15) + offset.Y);
                BinaryPrimitives.WriteSingleLittleEndian(vertex[8..], ((word >> 8) & 15) + offset.Z);
                BinaryPrimitives.WriteUInt16LittleEndian(vertex[12..], (ushort)((word >> 15) & 65535));
                vertex[14] = (byte)((faces[i + 1] >> (corner * 2)) & 3);
            }
        }
        return vertices;
    }

    public static uint[] Indices(BaseMesher mesh)
    {
        var faces = Faces(mesh);
        var indices = new uint[faces.Length / 2 * 6];
        ReadOnlySpan<uint> normal = [0, 1, 2, 0, 2, 3];
        ReadOnlySpan<uint> flipped = [1, 2, 3, 1, 3, 0];
        for (int i = 0; i < faces.Length; i += 2)
        {
            uint ao = faces[i + 1];
            var order = (ao & 3) + ((ao >> 4) & 3) > ((ao >> 2) & 3) + ((ao >> 6) & 3) ? flipped : normal;
            for (int j = 0; j < 6; j++) indices[i / 2 * 6 + j] = (uint)(i / 2 * 4) + order[j];
        }
        return indices;
    }
}
