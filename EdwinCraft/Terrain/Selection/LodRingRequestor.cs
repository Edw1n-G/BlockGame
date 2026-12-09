using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Player;

namespace EdwinCraft.Terrain.Selection;

/// <summary>
/// Keeps the LOD1 far-terrain ring loaded around the player. Independent of
/// <see cref="ChunkRequestor"/>: it recomputes the whole ring only when the player's LOD1
/// chunk or the distances change, requests missing chunks on the Background queue and
/// unloads chunks that left the ring. A chunk that left the ring because the LOD0 area moved over
/// it stays loaded (and drawn, see the renderer) until all eight LOD0 children have published
/// meshes, so fast travel does not open holes between the two levels; <see cref="ReleaseCovered"/>
/// drops it once they have.
/// </summary>
public sealed class LodRingRequestor
{
    private readonly PlayerCharacter _player;
    private readonly ChunkProvider _provider;
    private readonly GameSettings _settings;
    private readonly object _gate = new();
    private HashSet<ChunkCoord> _active = new();
    // LOD1 chunks outside the ring that wait for their LOD0 children, with the time they left it.
    private readonly Dictionary<ChunkCoord, long> _retiring = new();
    private ChunkCoord _target;
    private (ChunkCoord Center, int H0, int V0, int H1, int V1, bool On)? _applied;
    private bool _running, _stopping;
    private Task? _task;

    public LodRingRequestor(PlayerCharacter player, ChunkProvider provider, GameSettings? settings = null)
    {
        _player = player;
        _provider = provider;
        _settings = settings ?? provider.Settings;
        _player.OnChunkChanged += OnPlayerChunkChanged;
    }

    internal Task CurrentUpdate { get { lock (_gate) return _task ?? Task.CompletedTask; } }
    internal int ActiveCount { get { lock (_gate) return _active.Count; } }
    internal int RetiringCount { get { lock (_gate) return _retiring.Count; } }

    /// <summary>A retiring chunk is unloaded after this long even if its children never arrive (GPU budget, stalls).</summary>
    internal static TimeSpan RetireTimeout { get; set; } = TimeSpan.FromSeconds(20);

    private void OnPlayerChunkChanged(ChunkCoord chunk)
    {
        lock (_gate)
        {
            if (_stopping) return;
            _target = chunk;
            if (_running) return;
            _running = true;
            _task = Task.Run(Update);
        }
    }

    private void Update()
    {
        while (true)
        {
            ChunkCoord player;
            (ChunkCoord, int, int, int, int, bool) key;
            lock (_gate)
            {
                if (_stopping) { _running = false; return; }
                player = _target;
                // Wrap-around worlds: the ring (grown by one chunk for meshing) never reaches its own other side.
                key = (LodRing.ParentOf(player), WorldWrap.ClampRadius(_settings.RenderDistance, 0), _settings.VerticalRenderDistance,
                    WorldWrap.ClampRadius(_settings.Lod1Distance, 1, margin: 1), (_settings.VerticalRenderDistance + 1) / 2, _settings.Lod);
                if (_applied == key) { _running = false; return; }
            }

            var target = key.Item6
                ? LodRing.Calculate(player, key.Item2, key.Item3, key.Item4, key.Item5)
                : new HashSet<ChunkCoord>();
            // Request every target chunk: the provider skips loaded or pending ones, and this also
            // repairs the ring after "Unload All Chunks" cleared the provider behind our back.
            foreach (var coord in target)
            {
                if (Volatile.Read(ref _stopping)) break;
                _provider.RequestChunkInBackground(coord);
            }
            lock (_gate)
            {
                if (_stopping) { _running = false; return; }
                long now = Environment.TickCount64;
                foreach (var coord in _active)
                {
                    if (target.Contains(coord)) continue;
                    // Inner edge: LOD0 takes over, so keep drawing this chunk until it has.
                    if (key.Item6 && LodRing.CoveredByLod0(coord, player, key.Item2, key.Item3))
                        _retiring.TryAdd(coord, now);
                    else _provider.UnloadChunk(coord);
                }
                foreach (var coord in target) _retiring.Remove(coord);
                _active = target;
                _applied = key;
            }
        }
    }

    /// <summary>
    /// Unloads retiring LOD1 chunks whose LOD0 children are all resident, that the LOD0 area no longer
    /// covers (the player turned back), or that waited longer than <see cref="RetireTimeout"/>.
    /// Call once per frame; cheap when nothing is retiring.
    /// </summary>
    public void ReleaseCovered()
    {
        lock (_gate)
        {
            if (_retiring.Count == 0 || _stopping) return;
            var loaded = _provider.LoadedChunks;
            long now = Environment.TickCount64, timeout = (long)RetireTimeout.TotalMilliseconds;
            int h0 = _settings.RenderDistance, v0 = _settings.VerticalRenderDistance;
            List<ChunkCoord>? done = null;
            foreach (var (coord, since) in _retiring)
            {
                if (LodRing.ChildrenResident(coord, loaded) || now - since >= timeout ||
                    !_settings.Lod || !LodRing.CoveredByLod0(coord, _target, h0, v0))
                    (done ??= new()).Add(coord);
            }
            if (done is null) return;
            foreach (var coord in done)
            {
                _retiring.Remove(coord);
                _provider.UnloadChunk(coord);
            }
        }
    }

    /// <summary>Forgets the applied ring so the next notification requests it again (after a bulk unload).</summary>
    public void Invalidate()
    {
        lock (_gate) { _applied = null; _active.Clear(); _retiring.Clear(); }
    }

    /// <summary>Stops reacting to movement and waits for the current update.</summary>
    public bool Stop(TimeSpan? timeout = null)
    {
        Task? task;
        lock (_gate)
        {
            _stopping = true;
            _player.OnChunkChanged -= OnPlayerChunkChanged;
            task = _task;
        }
        try { return task is null || task.Wait(timeout ?? TimeSpan.FromSeconds(10)); }
        catch (AggregateException ex)
        {
            Console.Error.WriteLine($"[LodRingRequestor] Update failed: {ex.Flatten()}");
            return true;
        }
    }
}
