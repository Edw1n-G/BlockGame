using EdwinCraft.Core.Terrain.Chunks;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

internal sealed class GlChunkMeshFactory(GL gl) : IChunkGpuMeshFactory
{
    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces)
    {
        var mesh = new GlChunkMesh(gl);
        mesh.Create(faces);
        return mesh;
    }

    public void Update(IChunkGpuMesh mesh, ReadOnlySpan<uint> faces) =>
        ((GlChunkMesh)mesh).Update(faces);
}
