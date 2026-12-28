using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>
/// Passes on only requests for chunks the player could see (<see cref="ChunkSight"/>), such as no caves below a meadow. The
/// others wait until the player gets, or digs, to where they are in view. A chunk that was loaded stays until it is
/// unloaded from outside, also when it is out of sight again: the player may well turn back, and its data is there.
/// <para>
/// Far terrain knows nothing of this. Where a near chunk is not loaded, level 1 shows its place, so a chunk that comes a
/// moment late never leaves a hole.
/// </para>
/// </summary>
public sealed class VisibleChunkLoader : IChunkLoader
{
    private readonly IChunkLoader _loader;
    private readonly IChunkBlocks _blocks;
    private readonly bool[] _seeThrough;

    /// <summary>
    /// Chunks that may load at once: enough for every worker until the next round, few enough that near ones, which the
    /// flood often finds after far ones behind much air, do not queue for long.
    /// </summary>
    internal const int MaxLoading = 256;

    // Protects the sight and the loader's view of it. Held while the flood runs, so the main thread stays away from it.
    private readonly object _sightGate = new();
    private readonly ChunkSight _sight = new();
    // Wanted chunks that are not asked for yet, by their distance, and those that are and did not arrive yet.
    private readonly PriorityQueue<ChunkCoord, int> _waiting = new();
    private readonly HashSet<ChunkCoord> _loading = [];
    private ChunkCoord _center;
    private volatile bool _hasWaiting, _hasLoading;

    // What happened since the flood ran last; taken after the other lock, never before it, and only for a moment.
    private readonly object _newsGate = new();
    private List<(ChunkCoord Chunk, ushort[]? Open)> _arrived = [], _arrivedBefore = [];
    private List<(ChunkCoord Chunk, int Cell)> _opened = [], _openedBefore = [];
    private (ChunkCoord Chunk, int Cell)? _eye, _lastEye;
    private bool _news, _running, _stopping;
    private Task? _update;
    // While chunks stream in there is news all the time. Taking it in batches, by one task that stays for a while, costs a
    // fraction of starting one for each: the thread pool's idle threads keep a processor core busy each time.
    private static readonly TimeSpan BatchPause = TimeSpan.FromMilliseconds(1), Patience = TimeSpan.FromMilliseconds(500);

    /// <param name="loader">Is asked with a lock held, so its requests must not block either.</param>
    /// <param name="blocks">Tells what chunks are made of.</param>
    /// <param name="seeThrough">By block ID: whether one can see something behind or inside its cell.</param>
    public VisibleChunkLoader(IChunkLoader loader, IChunkBlocks blocks, bool[] seeThrough)
    {
        (_loader, _blocks, _seeThrough) = (loader, blocks, seeThrough);
        _blocks.ChunkArrived += OnArrived;
        _blocks.BlockChanged += OnBlockChanged;
    }

    public ChunkPipelineMetrics Metrics => _loader.Metrics;
    public Exception? LastFailure { get; private set; }

    /// <summary>Whether the flood is running or about to.</summary>
    public bool IsBusy { get { lock (_newsGate) return _news || _running || _hasWaiting; } }

    /// <summary>
    /// Whether every chunk in view arrived, too. A chunk that got lost keeps this false, so only tests wait for it.
    /// </summary>
    internal bool HasAllInView { get { lock (_newsGate) return !(_news || _running || _hasWaiting || _hasLoading); } }

    /// <summary>Where the player's eyes are, in blocks. Cheap enough for every frame.</summary>
    public void LookFrom(int x, int y, int z)
    {
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        var eye = (ChunkData.WorldToChunkCoord(x, y, z), ChunkData.ToIndex(lx, ly, lz));
        lock (_newsGate)
        {
            if (_lastEye == eye) return;
            _eye = _lastEye = eye;
            Wake();
        }
    }

    /// <summary>Lets the chunk load as soon as it is in view.</summary>
    public void RequestChunk(ChunkCoord coord)
    {
        lock (_sightGate) _sight.Admit(coord);
        lock (_newsGate) Wake();
    }

    public void UnloadChunk(ChunkCoord coord)
    {
        lock (_sightGate)
        {
            _sight.Remove(coord);
            _loading.Remove(coord);
            _loader.UnloadChunk(coord);
        }
    }

    public void UnloadLoadedChunks() => _loader.UnloadLoadedChunks();

    /// <summary>Stops asking for chunks and waits for the flood to end; false when it did not in time.</summary>
    public bool Stop(TimeSpan? timeout = null)
    {
        _blocks.ChunkArrived -= OnArrived;
        _blocks.BlockChanged -= OnBlockChanged;
        Task? update;
        lock (_newsGate)
        {
            (_stopping, _news, update) = (true, false, _update);
            Monitor.Pulse(_newsGate);
        }
        return update is null || update.Wait(timeout ?? TimeSpan.FromSeconds(10));
    }

    private void OnArrived(ChunkData data)
    {
        // On the thread that made the chunk, so that this is not left to one.
        var open = ChunkSight.OpenCells(data.Blocks, _seeThrough);
        lock (_newsGate)
        {
            _arrived.Add((data.Coord, open));
            Wake();
        }
    }

    private void OnBlockChanged(ChunkCoord coord, int cell, ushort block)
    {
        if (block != 0 && (block >= _seeThrough.Length || !_seeThrough[block])) return;
        lock (_newsGate)
        {
            _opened.Add((coord, cell));
            Wake();
        }
    }

    // Call under the lock for news.
    private void Wake()
    {
        if (_stopping) return;
        if (_news) return;
        _news = true;
        if (_update is null) _update = Task.Run(Update);
        else Monitor.Pulse(_newsGate);
    }

    private int DistanceSquared(ChunkCoord coord)
    {
        int x = WorldWrap.ChunkDelta(coord.X - _center.X, 0), y = (short)(coord.Y - _center.Y), z = WorldWrap.ChunkDelta(coord.Z - _center.Z, 0);
        return x * x + y * y + z * z;
    }

    private void MoveCenter(ChunkCoord center)
    {
        _center = center;
        var waiting = _waiting.UnorderedItems.Select(item => (item.Element, DistanceSquared(item.Element))).ToArray();
        _waiting.Clear();
        _waiting.EnqueueRange(waiting);
    }

    private void RequestNearest()
    {
        while (_loading.Count < MaxLoading && _waiting.TryDequeue(out var coord, out _))
        {
            // Unloaded before its turn came.
            if (!_sight.Has(coord)) continue;
            // Before asking: a loader may deliver at once.
            _loading.Add(coord);
            _loader.RequestChunk(coord);
        }
        (_hasWaiting, _hasLoading) = (_waiting.Count > 0, _loading.Count > 0);
    }

    private void Update()
    {
        while (true)
        {
            (ChunkCoord Chunk, int Cell)? eye;
            bool forgetLoading;
            lock (_newsGate)
            {
                _running = false;
                bool late = !_stopping && !_news && !Monitor.Wait(_newsGate, Patience) && _hasWaiting;
                if (_stopping || !_news && !late) { _update = null; return; }
                forgetLoading = late;
                (_news, _running) = (false, true);
                (eye, _eye) = (_eye, null);
                (_arrived, _arrivedBefore) = (_arrivedBefore, _arrived);
                (_opened, _openedBefore) = (_openedBefore, _opened);
            }
            try
            {
                lock (_sightGate)
                {
                    // Nothing arrives any more: what is still loading must have failed. It may not hold up the others.
                    if (forgetLoading) _loading.Clear();
                    foreach (var (chunk, open) in _arrivedBefore)
                    {
                        _sight.Open(chunk, open);
                        _loading.Remove(chunk);
                    }
                    foreach (var (chunk, cell) in _openedBefore) _sight.OpenCell(chunk, cell);
                    if (eye is { } place)
                    {
                        _sight.LookFrom(place.Chunk, place.Cell);
                        if (place.Chunk != _center) MoveCenter(place.Chunk);
                    }
                    foreach (var coord in _sight.Advance()) _waiting.Enqueue(coord, DistanceSquared(coord));
                    RequestNearest();
                }
            }
            catch (Exception ex)
            {
                LastFailure = ex;
                Console.Error.WriteLine($"[VisibleChunkLoader] Update failed: {ex}");
            }
            _arrivedBefore.Clear();
            _openedBefore.Clear();
            Thread.Sleep(BatchPause);
        }
    }
}
