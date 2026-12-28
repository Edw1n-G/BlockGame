using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Decides when a chunk needs a new mesh and whether a finished one still fits the chunk it was built from.</summary>
internal sealed class ChunkMeshPublisher(ChunkLifetimeStore lifetime, MeshRequestCoordinator requests, ChunkMeshResources resources, ChunkPipelineMetrics metrics)
{
    private readonly ChunkNeighbors _neighbors = new(lifetime.Data);

    /// <summary>Requests a replacement mesh; the current one stays visible until the new one is accepted.</summary>
    public void Remesh(ChunkCoord coord, bool urgent = false)
    {
        lock (lifetime.Gate)
        {
            if (!lifetime.Data.TryGetValue(coord, out var data)) return;
            if (data.MeshSourceReleased) return;
            // Invalidate queued uploads even if missing neighbors prevent a new build.
            data.InvalidateMesh();
            // Far-terrain chunks carry their own border samples and need no neighbors.
            if (!data.MeshesAlone && !_neighbors.HasAll(coord)) return;

            requests.Queue(coord, urgent);
        }
    }

    /// <summary>
    /// Reserves the first mesh of a chunk that needs no neighbors, for the worker that just made the chunk; null when it
    /// was unloaded meanwhile. Waiting for a frame to start it would limit how many can load per frame.
    /// </summary>
    public MeshRequest? ReserveFirst(ChunkCoord coord, ChunkData data)
    {
        lock (lifetime.Gate)
        {
            if (!lifetime.Data.TryGetValue(coord, out var current) || !ReferenceEquals(current, data)) return null;
            data.InvalidateMesh();
            return requests.Reserve(coord);
        }
    }

    public bool IsCurrent(BaseMesher mesh)
    {
        lock (lifetime.Gate) return CurrentSource(mesh) is not null;
    }

    /// <summary>Makes the mesh the resident one, or disposes it when its chunk changed or was unloaded meanwhile.</summary>
    public bool Accept(BaseMesher mesh)
    {
        lock (lifetime.Gate)
        {
            if (CurrentSource(mesh) is not { } data)
            {
                mesh.Dispose();
                return false;
            }

            if (resources.Resident.Publish(mesh) is { } oldMesh)
                resources.UnloadQueue.Enqueue(oldMesh);
            data.ReleaseMeshSource();
            long edited = data.TakeEditStamp();
            if (edited != 0) metrics.EditShown(System.Diagnostics.Stopwatch.GetTimestamp() - edited);
            return true;
        }
    }

    /// <summary>The loaded data the mesh was built from; null once it was edited, replaced or unloaded. Call under the gate.</summary>
    private ChunkData? CurrentSource(BaseMesher mesh) =>
        mesh.SourceChunkData is { } source && lifetime.Data.TryGetValue(mesh.ChunkPosition, out var current) &&
        ReferenceEquals(current, source) && current.MeshRevision == mesh.SourceMeshRevision ? current : null;
}
