using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Meshing;
using System.Collections.Concurrent;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Owns mesh queues and pools; disposal must run on the graphics thread.</summary>
internal sealed class ChunkMeshResources(object lifetimeGate) : IDisposable
{
    public BoundedConcurrentPool<List<uint>> FaceListPool { get; } = new(Environment.ProcessorCount);
    public ConcurrentQueue<BaseMesher> UploadQueue { get; } = new();
    public ConcurrentQueue<BaseMesher> UrgentUploadQueue { get; } = new();
    public ConcurrentQueue<BaseMesher> FarUploadQueue { get; } = new();
    public ConcurrentQueue<BaseMesher> UnloadQueue { get; } = new();
    public ResidentChunkMeshes Resident { get; } = new(lifetimeGate);

    public void Dispose()
    {
        foreach (var mesh in Resident.ByCoordinate.Values) mesh.Dispose();
        Resident.Clear();
        while (UploadQueue.TryDequeue(out var mesh)) mesh.Dispose();
        while (UrgentUploadQueue.TryDequeue(out var mesh)) mesh.Dispose();
        while (FarUploadQueue.TryDequeue(out var mesh)) mesh.Dispose();
        while (UnloadQueue.TryDequeue(out var mesh)) mesh.Dispose();
        while (FaceListPool.TryDequeue(out _)) { }
    }
}
