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
    /// <summary>
    /// The same, with direction groups (default: ungrouped) and the record at which skirts start (-1: none); the
    /// groups end where the skirts start. A renderer may skip groups facing away and leave the skirts out.
    /// </summary>
    IChunkGpuMesh Create(ReadOnlySpan<uint> faces, System.Numerics.Matrix4x4 model, bool smooth, Meshing.FaceGroups groups, int skirtStart) => Create(faces, model, smooth);
    /// <summary>Uploads block faces whose records are grouped by direction, so a renderer can skip whole groups.</summary>
    IChunkGpuMesh Create(ReadOnlySpan<uint> faces, System.Numerics.Matrix4x4 model, Meshing.FaceGroups groups) => Create(faces, model);
    void Update(IChunkGpuMesh mesh, ReadOnlySpan<uint> faces);
}
