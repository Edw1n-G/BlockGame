using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Meshing;
using System.Collections.Concurrent;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Owns mesh queues and pools; disposal must run on the graphics thread.</summary>
internal sealed class ChunkMeshResources : IDisposable
{
    public ConcurrentQueue<PooledMeshBuffer> VramPool { get; } = new();
    public BoundedConcurrentPool<List<byte>> VertexListPool { get; } = new(Environment.ProcessorCount);
    public BoundedConcurrentPool<List<uint>> IndexListPool { get; } = new(Environment.ProcessorCount);
    public ConcurrentQueue<BaseMesher> UploadQueue { get; } = new();
    public ConcurrentQueue<BaseMesher> UnloadQueue { get; } = new();
    public ConcurrentDictionary<ChunkCoord, BaseMesher> LoadedChunks { get; } = new();

    public void Dispose()
    {
        foreach (var mesh in LoadedChunks.Values) mesh.Dispose();
        LoadedChunks.Clear();
        while (UploadQueue.TryDequeue(out var mesh)) mesh.Dispose();
        while (UnloadQueue.TryDequeue(out var mesh)) mesh.Dispose();
        while (VramPool.TryDequeue(out var buffer)) buffer.Mesh.Dispose();
        while (VertexListPool.TryDequeue(out _)) { }
        while (IndexListPool.TryDequeue(out _)) { }
    }
}
