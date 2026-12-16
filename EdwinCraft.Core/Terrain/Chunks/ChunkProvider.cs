using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using System.Collections.Concurrent;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>One mesh build; urgent requests come from block edits and skip the streaming backlog.</summary>
public readonly record struct MeshRequest(ChunkCoord Coord, long Generation, bool Urgent = false);

/// <summary>Coordinates chunk data, generation, remeshing, and mesh residency for one engine instance.</summary>
public class ChunkProvider : IDisposable, Lod.IEditedTerrain
{
    public EdwinCraft.Core.Diagnostics.ChunkPipelineMetrics Metrics { get; } = new();
    public ConcurrentDictionary<ChunkCoord, ChunkData> Chunkdata => _lifetime.Data;
    
    public ConcurrentDictionary<ChunkCoord, long> QueuedForMeshing => _meshRequests.Queued;
    private readonly MeshRequestCoordinator _meshRequests = new();
    private readonly ChunkBlockAccess _blockAccess;
    private readonly ChunkLifetimeStore _lifetime = new();
    
    
    public BoundedConcurrentPool<List<uint>> FaceListPool => _resources.FaceListPool;
    
    
    public ConcurrentQueue<MeshRequest> PendingMeshRequests => _meshRequests.Pending;
    /// <summary>Far-terrain (LOD 1 and up) mesh requests, dispatched after the LOD0 ones.</summary>
    public ConcurrentQueue<MeshRequest> FarPendingMeshRequests => _meshRequests.FarPending;
    internal int MeshJobsInFlight => _meshRequests.InFlight;

    /// <summary>Completed CPU meshes awaiting upload on the main thread.</summary>
    public ConcurrentQueue<BaseMesher> UploadQueue => _resources.UploadQueue;

    /// <summary>Completed meshes of edited chunks; the renderer uploads all of them first, outside its time budget.</summary>
    public ConcurrentQueue<BaseMesher> UrgentUploadQueue => _resources.UrgentUploadQueue;

    /// <summary>Completed far-terrain meshes; the renderer uploads them with the budget left after <see cref="UploadQueue"/>.</summary>
    public ConcurrentQueue<BaseMesher> FarUploadQueue => _resources.FarUploadQueue;

    /// <summary>Edit remeshes waiting for dispatch (normally empty: edits dispatch immediately).</summary>
    public ConcurrentQueue<MeshRequest> UrgentMeshRequests => _meshRequests.Urgent;
    
    /// <summary>Looks up resident meshes by coordinate. Publish and unload through the provider.</summary>
    public IReadOnlyDictionary<ChunkCoord, BaseMesher> LoadedChunks => _resources.Resident.ByCoordinate;

    internal ReadOnlySpan<BaseMesher> GetRenderSnapshot() => _resources.Resident.GetFrameSnapshot();
    
    /// <summary>Coordinates whose resident mesh changed since the last call (see <see cref="ResidentChunkMeshes.TakeChanges"/>).</summary>
    internal void TakeResidentChanges(List<ChunkCoord> destination) => _resources.Resident.TakeChanges(destination);

    /// <summary>Retired meshes awaiting disposal on the main thread.</summary>
    public ConcurrentQueue<BaseMesher> UnloadQueue => _resources.UnloadQueue;
    
    private readonly JobScheduler? _jobScheduler;
    
    private readonly GameSettings _settings;

    public GameSettings Settings => _settings;
    
    public JobScheduler? JobScheduler => _jobScheduler;

    private readonly ChunkMeshResources _resources;
    internal IChunkGpuMeshFactory GpuMeshFactory { get; }

    /// <summary>
    /// The engine's blocks, for edit rules that depend on them (lantern light remeshes all neighbours). Set by
    /// <see cref="EngineContext"/>; without it, edits remesh only the touched chunks.
    /// </summary>
    public BlockRegistry? BlockRegistry { get; set; }

    /// <summary>Optional disk store: edited chunks are saved on unload and loaded instead of regenerated.</summary>
    public ChunkStore? Store { get; set; }
    
    public ChunkProvider(IChunkGpuMeshFactory gpuMeshFactory, JobScheduler? jobScheduler = null, GameSettings? settings = null)
    {
        _resources = new(_lifetime.Gate);
        GpuMeshFactory = gpuMeshFactory;
        _blockAccess = new ChunkBlockAccess(Chunkdata, coord => RemeshChunk(coord, urgent: true), () => BlockRegistry);
        _jobScheduler = jobScheduler;
        // Without settings, the defaults: never another engine's settings.
        _settings = settings ?? new GameSettings();
    }

    /// <summary>Requests generation of a chunk unless it is already loaded or pending.</summary>
    public virtual void RequestChunk(ChunkCoord coord)
    {
        if (_jobScheduler is null) return;
        long? generation = BeginChunkRequest(coord);
        if (generation is null) return;
        Metrics.Requested();
        var job = new ChunkLoadOrGenerateJob(coord, generation.Value);
        if (!_jobScheduler.Enqueue(job, JobPriority.Streaming)) CompleteChunkRequest(coord, generation.Value);
    }

    /// <summary>Requests a chunk on the Background queue, for far terrain that must not delay nearby chunks.</summary>
    public void RequestChunkInBackground(ChunkCoord coord)
    {
        if (_jobScheduler is null) return;
        long? generation = BeginChunkRequest(coord);
        if (generation is null) return;
        Metrics.Requested();
        var job = new ChunkLoadOrGenerateJob(coord, generation.Value);
        if (!_jobScheduler.Enqueue(job, JobPriority.Background)) CompleteChunkRequest(coord, generation.Value);
    }

    internal long? BeginChunkRequest(ChunkCoord coord) => _lifetime.Begin(coord, () => LoadedChunks.ContainsKey(coord));
    internal bool IsRequestCurrent(ChunkCoord coord, long generation) => _lifetime.IsCurrent(coord, generation);
    internal bool TryPublishChunkData(ChunkCoord coord, long generation, ChunkData data) => _lifetime.Publish(coord, generation, data);
    internal void CompleteChunkRequest(ChunkCoord coord, long generation) => _lifetime.Complete(coord, generation);

    /// <summary>Bounds scheduled/running mesh jobs plus completed uploads by MaxChunkMeshesInRam (far terrain by its own limit).</summary>
    public void RequestMeshes()
    {
        _meshRequests.Dispatch(_settings.MaxChunkMeshesInRam, UploadQueue, _jobScheduler, this, FarUploadQueue);
    }

    /// <summary>Edits a loaded chunk and invalidates meshes atomically with respect to unload.</summary>
    public bool ModifyBlock(int worldX, int worldY, int worldZ, ushort newBlockId)
    {
        // Keep lookup, edit and remesh invalidation in the same lifetime as unload.
        bool modified;
        lock (_lifetime.Gate)
            modified = _blockAccess.ModifyBlock(worldX, worldY, worldZ, newBlockId);
        // Start the remesh now rather than at the end of the frame (outside the lifetime lock).
        if (modified) _meshRequests.DispatchUrgent(_jobScheduler, this);
        return modified;
    }

    /// <summary>
    /// Requests a replacement mesh while keeping the current mesh visible until acceptance.
    /// Urgent requests (block edits) jump ahead of streaming meshes for meshing and upload.
    /// </summary>
    public void RemeshChunk(ChunkCoord coord, bool urgent = false)
    {
        lock (_lifetime.Gate)
        {
            if (!Chunkdata.TryGetValue(coord, out var data)) return;
            if (data.MeshSourceReleased) return;
            // Invalidate queued uploads even if missing neighbors prevent a new build.
            data.InvalidateMesh();
            // Far-terrain chunks carry their own border samples and need no neighbors.
            if (!data.MeshesAlone && !ChunkNeighbors.HasAll(Chunkdata, coord)) return;

            _meshRequests.Queue(coord, urgent);
        }
    }

    internal void QueueMesh(ChunkCoord coord) => _meshRequests.Queue(coord);

    internal bool CompleteMeshRequest(MeshRequest request) => _meshRequests.Complete(request);

    /// <summary>Cheap early check; acceptance must still be checked after GPU upload.</summary>
    public bool IsUploadCurrent(BaseMesher mesh)
    {
        lock (_lifetime.Gate)
            return mesh.SourceChunkData is not null &&
                   Chunkdata.TryGetValue(mesh.ChunkPosition, out var current) &&
                   ReferenceEquals(current, mesh.SourceChunkData) && current.MeshRevision == mesh.SourceMeshRevision;
    }

    /// <summary>Installs only a mesh built from the current chunk lifetime.</summary>
    public bool AcceptUpload(BaseMesher mesh)
    {
        lock (_lifetime.Gate)
        {
            if (mesh.SourceChunkData is null ||
                !Chunkdata.TryGetValue(mesh.ChunkPosition, out var current) ||
                !ReferenceEquals(current, mesh.SourceChunkData) || current.MeshRevision != mesh.SourceMeshRevision)
            {
                mesh.Dispose();
                return false;
            }

            if (_resources.Resident.Publish(mesh) is { } oldMesh)
                UnloadQueue.Enqueue(oldMesh);
            current.ReleaseMeshSource();
            long edited = current.TakeEditStamp();
            if (edited != 0) Metrics.EditShown(System.Diagnostics.Stopwatch.GetTimestamp() - edited);
            return true;
        }
    }

    public ChunkData? GetChunkData(ChunkCoord coord)
    {
        Chunkdata.TryGetValue(coord, out ChunkData? data);
        return data;
    }

    /// <summary>Reads a world-space block ID, returning air when its chunk is not loaded.</summary>
    public ushort GetBlockAt(int worldX, int worldY, int worldZ) => _blockAccess.GetBlockAt(worldX, worldY, worldZ);

    public void UnloadChunk(ChunkCoord coord)
    {
        lock (_lifetime.Gate)
        {
            if (_resources.Resident.Remove(coord) is { } chunk)
                UnloadQueue.Enqueue(chunk);

            if (Chunkdata.TryRemove(coord, out var data) && data.HasEdits)
            {
                Store?.Save(data);
                RefreshFarParents(coord);
            }
            _lifetime.Cancel(coord);
            // Unload drops whichever request currently owns this coordinate.
            _meshRequests.Forget(coord);
        }
    }

    /// <summary>
    /// Real blocks of an edited LOD0 chunk (loaded with edits, or saved), for far terrain to mip in; null when the
    /// generator's terrain is still right there.
    /// </summary>
    public ChunkData? Edited(ChunkCoord coord)
    {
        bool saved = Store?.HasSaved(coord) == true;
        if (Chunkdata.TryGetValue(coord, out var loaded) && (loaded.HasEdits || saved)) return loaded;
        return saved ? Store?.TryLoad(coord) : null;
    }

    /// <inheritdoc />
    public bool AnyWithin(ChunkCoord node) => Store?.HasSavedWithin(node) == true;

    /// <summary>
    /// Builds the loaded far chunks again whose samples cover an edited LOD0 chunk (its ancestor on each level that
    /// mips edits in, and the neighbors whose border samples reach into it), so the edit shows once the player has
    /// walked away. Call under the lifetime gate.
    /// </summary>
    private void RefreshFarParents(ChunkCoord coord)
    {
        if (coord.LodLevel != 0 || _jobScheduler is null) return;
        Span<ChunkCoord> nodes = stackalloc ChunkCoord[27];
        for (int level = 1; level <= Lod.LodMipper.MaxSmoothLevel; level++)
        {
            int count = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                var node = new ChunkCoord(WorldWrap.Chunk((coord.X + dx) >> level, level), (coord.Y + dy) >> level,
                    WorldWrap.Chunk((coord.Z + dz) >> level, level), (byte)level);
                if (nodes[..count].Contains(node)) continue;
                nodes[count++] = node;
                // Blocky far levels above LOD1 still sample the generator only.
                if (Chunkdata.TryGetValue(node, out var current) && (current.IsSmooth || level == 1))
                    _jobScheduler.Enqueue(new FarChunkRefreshJob(node, current), JobPriority.Background);
            }
        }
    }

    /// <summary>Puts rebuilt far data in place of <paramref name="old"/> if that is still loaded, then remeshes it.</summary>
    internal bool ReplaceFarChunkData(ChunkCoord coord, ChunkData old, ChunkData replacement)
    {
        lock (_lifetime.Gate)
            if (!Chunkdata.TryUpdate(coord, replacement, old)) return false;
        RemeshChunk(coord);
        return true;
    }

    public IEnumerable<BaseMesher> GetLoadedChunks()
    {
        return LoadedChunks.Values;
    }

    public bool IsChunkLoaded(ChunkCoord coord)
    {
        return LoadedChunks.ContainsKey(coord);
    }

    /// <summary>
    /// Queues every loaded chunk with edits since its last save for writing, so a crash loses at most
    /// the edits since the last call. Returns the number of chunks queued.
    /// </summary>
    public int SaveEditedChunks()
    {
        if (Store is not { } store) return 0;
        int saved = 0;
        lock (_lifetime.Gate)
            foreach (var data in Chunkdata.Values)
            {
                if (!data.HasUnsavedEdits) continue;
                int version = data.EditVersion;
                store.Save(data);
                data.MarkSaved(version);
                saved++;
            }
        return saved;
    }

    /// <summary>
    /// Saves pending edits, then stops loading and saving chunks for the rest of the session. Used when
    /// the terrain no longer comes from the saved world's graph (live node editing), so edits of that
    /// terrain never mix into the world's save folder.
    /// </summary>
    public void DetachStore()
    {
        SaveEditedChunks();
        Store = null;
    }

    public void Dispose()
    {
        _resources.Dispose();
        (GpuMeshFactory as IDisposable)?.Dispose();
        if (Store is { } store)
            lock (_lifetime.Gate)
                foreach (var data in Chunkdata.Values)
                    if (data.HasEdits) store.Save(data);
        Chunkdata.Clear();
        lock (_lifetime.Gate) _lifetime.ClearPending();
        QueuedForMeshing.Clear();
        while (PendingMeshRequests.TryDequeue(out _)) { }
        while (FarPendingMeshRequests.TryDequeue(out _)) { }
    }

    // =========================================================================
    // Static facade for the active engine context.
    // =========================================================================

    private static ChunkProvider? _fallbackInstance;
    
    /// <summary>Resolves the active context's provider, falling back to a default provider.</summary>
    public static ChunkProvider Current
    {
        get => EngineContext.Current?.ChunkProvider ?? (_fallbackInstance ??= new ChunkProvider(NullChunkGpuMeshFactory.Instance));
        set => _fallbackInstance = value;
    }
}
