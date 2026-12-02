namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Handle to an uploaded chunk mesh.</summary>
public interface IChunkGpuMesh : IDisposable
{
    /// <summary>Owned packed face capacity in bytes, including page padding; excludes shared and driver overhead.</summary>
    ulong AllocatedBytes { get; }

    bool CanReuse { get; }

    /// <summary>Releases GPU allocation ownership. Must run on the main thread.</summary>
    new void Dispose();
}
