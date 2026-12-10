namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Uploads completed CPU mesh data on the main thread.</summary>
public interface IChunkGpuMeshFactory
{
    IChunkGpuMesh Create(ReadOnlySpan<uint> faces);
    IChunkGpuMesh Create(ReadOnlySpan<uint> faces, System.Numerics.Matrix4x4 model) => Create(faces);
    /// <summary>
    /// Uploads a mesh; <paramref name="smooth"/> marks smooth far-terrain triangles (<c>SurfaceNets</c> format: two
    /// 8-byte records per triangle) instead of packed block faces.
    /// </summary>
    IChunkGpuMesh Create(ReadOnlySpan<uint> faces, System.Numerics.Matrix4x4 model, bool smooth) => Create(faces, model);
    void Update(IChunkGpuMesh mesh, ReadOnlySpan<uint> faces);
}
