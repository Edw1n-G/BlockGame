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

/// <summary>
/// The chunks of one engine instance. The work is done by its parts: <see cref="ChunkRequests"/> starts loading,
/// <see cref="ChunkBlockAccess"/> reads and edits blocks, <see cref="ChunkMeshPublisher"/> keeps meshes up to date,
/// <see cref="EditedChunks"/> saves edits and <see cref="FarChunkRefresher"/> carries them into far terrain. This class
/// puts them together and handles what touches several of them at once, such as unloading.
/// </summary>
public sealed class ChunkProvider : IDisposable, IChunkLoader, IChunkBlocks, Lod.IEditedTerrain
{
    public EdwinCraft.Core.Diagnostics.ChunkPipelineMetrics Metrics { get; } = new();
    public ConcurrentDictionary<ChunkCoord, ChunkData> Chunkdata => _lifetime.Data;
    
    public ConcurrentDictionary<ChunkCoord, long> QueuedForMeshing => _meshRequests.Queued;
    private readonly MeshRequestCoordinator _meshRequests = new();
    private readonly ChunkBlockAccess _blockAccess;
    private readonly ChunkLifetimeStore _lifetime = new();
    private readonly ChunkRequests _requests;
    private readonly ChunkMeshPublisher _meshes;
    private readonly EditedChunks _edits;
    private readonly FarChunkRefresher _farChunks;
    private readonly RestingChunks _resting = new();
    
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
    public ChunkStore? Store { get => _edits.Store; set => _edits.Store = value; }
    
    public ChunkProvider(IChunkGpuMeshFactory gpuMeshFactory, JobScheduler? jobScheduler = null, GameSettings? settings = null)
    {
        _resources = new(_lifetime.Gate);
        GpuMeshFactory = gpuMeshFactory;
        _jobScheduler = jobScheduler;
        _requests = new(_lifetime, _resources.Resident, jobScheduler, Metrics);
        _meshes = new(_lifetime, _meshRequests, _resources, Metrics);
        _edits = new(_lifetime);
        _farChunks = new(_lifetime, _meshes, jobScheduler);
        _blockAccess = new ChunkBlockAccess(Chunkdata, coord => _meshes.Remesh(coord, urgent: true), () => BlockRegistry);
        // Without settings, the defaults: never another engine's settings.
        _settings = settings ?? new GameSettings();
    }

    /// <summary>Which far terrain is worth making on a planet with a deep world; the <see cref="Lod.LodStreamer"/> follows the viewer with it.</summary>
    public Planet.Deep.DeepSide Side { get => _side; internal set => _side = value; }
    private volatile Planet.Deep.DeepSide _side;

    /// <summary>Requests generation of a chunk unless it is already loaded or pending.</summary>
    public void RequestChunk(ChunkCoord coord) => _requests.Request(coord, JobPriority.Streaming);

    /// <summary>Requests a chunk on the Background queue, for far terrain that must not delay nearby chunks.</summary>
    public void RequestChunkInBackground(ChunkCoord coord) => _requests.Request(coord, JobPriority.Background);

    internal long? BeginChunkRequest(ChunkCoord coord) => _requests.Begin(coord);
    internal bool IsRequestCurrent(ChunkCoord coord, long generation) => _lifetime.IsCurrent(coord, generation);
    internal bool TryPublishChunkData(ChunkCoord coord, long generation, ChunkData data)
    {
        if (!_lifetime.Publish(coord, generation, data)) return false;
        if (coord.LodLevel == 0) ChunkArrived?.Invoke(data);
        return true;
    }

    /// <inheritdoc />
    public event Action<ChunkData>? ChunkArrived;
    /// <inheritdoc />
    public event Action<ChunkCoord, int, ushort>? BlockChanged;
    internal void CompleteChunkRequest(ChunkCoord coord, long generation) => _lifetime.Complete(coord, generation);

    /// <summary>Bounds scheduled/running mesh jobs plus completed uploads by MaxChunkMeshesInRam (far terrain by its own limit).</summary>
    public void RequestMeshes()
    {
        _resting.Update();
        _meshRequests.Dispatch(_settings.MaxChunkMeshesInRam, UploadQueue, _jobScheduler, this, FarUploadQueue);
    }

    /// <summary>Whether no chunk waits any more to pack its blocks (see <see cref="ChunkData.Rest"/>), as after loading or an edit.</summary>
    internal bool AllRest => _resting.Waiting == 0;

    /// <summary>Edits a loaded chunk and invalidates meshes atomically with respect to unload.</summary>
    public bool ModifyBlock(int worldX, int worldY, int worldZ, ushort newBlockId)
    {
        // Keep lookup, edit and remesh invalidation in the same lifetime as unload.
        bool modified;
        lock (_lifetime.Gate)
            modified = _blockAccess.ModifyBlock(worldX, worldY, worldZ, newBlockId);
        // Start the remesh now rather than at the end of the frame (outside the lifetime lock).
        if (!modified) return false;
        _meshRequests.DispatchUrgent(_jobScheduler, this);
        var (localX, localY, localZ) = ChunkData.WorldToLocal(worldX, worldY, worldZ);
        BlockChanged?.Invoke(ChunkData.WorldToChunkCoord(worldX, worldY, worldZ), ChunkData.ToIndex(localX, localY, localZ), newBlockId);
        return true;
    }

    /// <summary>
    /// Changes many blocks of a full-resolution chunk, wherever it is: in memory, or only in the saved world. One that is
    /// neither will be generated when it is needed, so there only far terrain is told that it looks different now.
    /// False, and nothing happens, while the chunk is on its way and nobody knows yet what it holds: ask again later.
    /// </summary>
    /// <param name="rewrite">Changes a copy of the blocks, in the order of <see cref="ChunkData.ToIndex"/>.</param>
    public bool Rewrite(ChunkCoord coord, Action<ushort[]> rewrite)
    {
        List<int> changed = [];
        ushort[] blocks = [];
        lock (_lifetime.Gate)
        {
            if (Chunkdata.TryGetValue(coord, out var loaded))
            {
                blocks = Copy(loaded);
                rewrite(blocks);
                changed = _blockAccess.Rewrite(loaded, blocks);
            }
            else if (_lifetime.IsPending(coord)) return false;
            else
            {
                if (Store is { } store && store.HasSaved(coord) && store.TryLoad(coord) is { } saved)
                {
                    blocks = Copy(saved);
                    rewrite(blocks);
                    store.Save(new ChunkData(coord, blocks) { LostBlocks = saved.LostBlocks });
                }
                _farChunks.RefreshAbove(coord);
            }
        }
        if (changed.Count == 0) return true;
        _meshRequests.DispatchUrgent(_jobScheduler, this);
        foreach (int cell in changed) BlockChanged?.Invoke(coord, cell, blocks[cell]);
        return true;

        static ushort[] Copy(ChunkData data) => data.Blocks is { } full ? (ushort[])full.Clone() : new ushort[ChunkData.BlockCount];
    }

    /// <summary>
    /// Requests a replacement mesh while keeping the current mesh visible until acceptance.
    /// Urgent requests (block edits) jump ahead of streaming meshes for meshing and upload.
    /// </summary>
    public void RemeshChunk(ChunkCoord coord, bool urgent = false) => _meshes.Remesh(coord, urgent);

    /// <inheritdoc cref="ChunkMeshPublisher.ReserveFirst"/>
    internal MeshRequest? ReserveFirstMesh(ChunkCoord coord, ChunkData data) => _meshes.ReserveFirst(coord, data);

    internal void QueueMesh(ChunkCoord coord) => _meshRequests.Queue(coord);

    internal bool CompleteMeshRequest(MeshRequest request) => _meshRequests.Complete(request);

    /// <summary>Cheap early check; acceptance must still be checked after GPU upload.</summary>
    public bool IsUploadCurrent(BaseMesher mesh) => _meshes.IsCurrent(mesh);

    /// <summary>Installs only a mesh built from the current chunk lifetime.</summary>
    public bool AcceptUpload(BaseMesher mesh)
    {
        if (!_meshes.Accept(mesh)) return false;
        // Far chunks keep no blocks at all once they are meshed.
        if (mesh.SourceChunkData is { MeshesAlone: false } data) _resting.Add(data);
        return true;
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
                _edits.SaveBeforeUnload(data);
                _farChunks.RefreshAbove(coord);
            }
            _lifetime.Cancel(coord);
            // Unload drops whichever request currently owns this coordinate.
            _meshRequests.Forget(coord);
        }
    }

    /// <inheritdoc />
    public void UnloadLoadedChunks()
    {
        foreach (var coord in LoadedChunks.Keys.ToList()) UnloadChunk(coord);
        foreach (var coord in Chunkdata.Keys.ToList()) UnloadChunk(coord);
    }

    /// <inheritdoc />
    public ChunkData? Edited(ChunkCoord coord) => _edits.Edited(coord);

    /// <inheritdoc />
    public bool AnyWithin(ChunkCoord node) => _edits.AnyWithin(node);

    /// <summary>Puts rebuilt far data in place of <paramref name="old"/> if that is still loaded, then remeshes it.</summary>
    internal bool ReplaceFarChunkData(ChunkCoord coord, ChunkData old, ChunkData replacement) => _farChunks.Replace(coord, old, replacement);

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
    public int SaveEditedChunks() => _edits.SaveLoaded();

    /// <summary>
    /// Saves pending edits, then stops loading and saving chunks for the rest of the session. Used when
    /// the terrain no longer comes from the saved world's graph (live node editing), so edits of that
    /// terrain never mix into the world's save folder.
    /// </summary>
    public void DetachStore() => _edits.DetachStore();

    public void Dispose()
    {
        _resources.Dispose();
        (GpuMeshFactory as IDisposable)?.Dispose();
        SaveEditedChunks();
        Chunkdata.Clear();
        _resting.Clear();
        lock (_lifetime.Gate) _lifetime.ClearPending();
        QueuedForMeshing.Clear();
        while (PendingMeshRequests.TryDequeue(out _)) { }
        while (FarPendingMeshRequests.TryDequeue(out _)) { }
    }
}
