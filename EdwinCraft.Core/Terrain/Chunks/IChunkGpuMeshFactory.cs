namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Uploads completed CPU mesh data on the main thread.</summary>
public interface IChunkGpuMeshFactory
{
    IChunkGpuMesh Create(ReadOnlySpan<uint> faces);
    void Update(IChunkGpuMesh mesh, ReadOnlySpan<uint> faces);
}
