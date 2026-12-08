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
/// unloads chunks that left the ring.
/// </summary>
public sealed class LodRingRequestor
{
    private readonly PlayerCharacter _player;
    private readonly ChunkProvider _provider;
    private readonly GameSettings _settings;
    private readonly object _gate = new();
    private HashSet<ChunkCoord> _active = new();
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
                foreach (var coord in _active)
                    if (!target.Contains(coord)) _provider.UnloadChunk(coord);
                _active = target;
                _applied = key;
            }
        }
    }

    /// <summary>Forgets the applied ring so the next notification requests it again (after a bulk unload).</summary>
    public void Invalidate()
    {
        lock (_gate) { _applied = null; _active.Clear(); }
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
