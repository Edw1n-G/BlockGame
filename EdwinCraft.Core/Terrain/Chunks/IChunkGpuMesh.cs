namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Handle to an uploaded chunk mesh.</summary>
public interface IChunkGpuMesh : IDisposable
{
    /// <summary>Allocated vertex and index buffer capacity in bytes; excludes driver overhead.</summary>
    ulong AllocatedBytes { get; }

    bool CanReuse { get; }

    /// <summary>Releases the GPU buffers. Must run on the main thread.</summary>
    new void Dispose();
}
