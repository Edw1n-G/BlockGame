using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Player;

namespace EdwinCraft.Terrain.Selection;

/// <summary>
/// Keeps the far-terrain rings (LOD1 up to <see cref="GameSettings.LodLevels"/>) loaded around the player. Independent
/// of <see cref="ChunkRequestor"/>: it recomputes the rings only when the player's LOD1 chunk or the distances change,
/// requests missing chunks on the Background queue (inner levels first) and unloads chunks that left their ring. A
/// chunk that left its ring because the level below moved over it stays loaded (and drawn, see the renderer) until
/// all eight children have published meshes, so fast travel does not open holes between two levels;
/// <see cref="ReleaseCovered"/> drops it once they have.
/// </summary>
public sealed class LodRingRequestor
{
    private readonly PlayerCharacter _player;
    private readonly ChunkProvider _provider;
    private readonly GameSettings _settings;
    private readonly object _gate = new();
    private HashSet<ChunkCoord> _active = new();
    // Far chunks outside their ring that wait for their children, with the time they left it.
    private readonly Dictionary<ChunkCoord, long> _retiring = new();
    private ChunkCoord _target;
    private Rings? _applied;
    private bool _running, _stopping;
    private Task? _task;

    /// <summary>
    /// Ring radii per level (index 0 = the LOD0 selection), clamped for wrap-around worlds, and the player's LOD1 chunk.
    /// Levels the wrap period cannot tile are left out.
    /// </summary>
    internal sealed record Rings(ChunkCoord Center, int[] Horizontal, int[] Vertical, bool Smooth)
    {
        public int Levels => Horizontal.Length - 1;
        public bool Equals(Rings? other) => other is not null && Center.Equals(other.Center) && Smooth == other.Smooth &&
            Horizontal.AsSpan().SequenceEqual(other.Horizontal) && Vertical.AsSpan().SequenceEqual(other.Vertical);
        public override int GetHashCode() => Center.GetHashCode();
    }

    /// <summary>The rings the settings ask for around a LOD0 chunk; no levels when LOD is off.</summary>
    internal static Rings RingsFor(IClientSettings settings, ChunkCoord player)
    {
        int levels = settings.Lod ? Math.Clamp(settings.LodLevels, 1, GameSettings.MaxLodLevels) : 0;
        // A wrap period that is not a whole number of a level's chunks cannot hold that level's grid.
        while (levels > 0 && WorldWrap.Enabled && WorldWrap.PeriodChunks % (1 << levels) != 0) levels--;
        var h = new int[levels + 1];
        var v = new int[levels + 1];
        h[0] = WorldWrap.ClampRadius(settings.RenderDistance, 0);
        v[0] = settings.VerticalRenderDistance;
        for (int level = 1; level <= levels; level++)
        {
            // Each ring reaches far enough past the one inside it to stay nested (LodRing.NestedRadius); the ring,
            // grown by one chunk for meshing, never reaches its own other side.
            h[level] = WorldWrap.ClampRadius(Math.Max(settings.Lod1Distance, LodRing.NestedRadius(h[level - 1])), level, margin: 1);
            v[level] = Math.Max(LodRing.VerticalRadius(settings.VerticalRenderDistance, level), LodRing.NestedRadius(v[level - 1]));
        }
        return new Rings(LodRing.ParentOf(player), h, v, settings.SmoothFarTerrain);
    }

    /// <summary>Distance in blocks to the outer edge of the farthest level that loads (0 = LOD off).</summary>
    public static float OuterEdgeBlocks(IClientSettings settings)
    {
        var rings = RingsFor(settings, default);
        float edge = 0;
        for (int level = 1; level <= rings.Levels; level++)
            edge = Math.Max(edge, Math.Max(1, rings.Horizontal[level] - 0.5f) * (16 << level));
        return edge;
    }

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
            Rings rings;
            lock (_gate)
            {
                if (_stopping) { _running = false; return; }
                player = _target;
                rings = RingsFor(_settings, player);
                if (rings.Equals(_applied)) { _running = false; return; }
            }

            if (_applied is { } previous && previous.Smooth != rings.Smooth)
            {
                // Smooth and blocky chunks are generated differently: reload the levels that switch.
                lock (_gate)
                {
                    foreach (var coord in _active)
                        if (coord.LodLevel >= GameSettings.FirstSmoothLodLevel) _provider.UnloadChunk(coord);
                    _active.RemoveWhere(c => c.LodLevel >= GameSettings.FirstSmoothLodLevel);
                    foreach (var coord in _retiring.Keys.Where(c => c.LodLevel >= GameSettings.FirstSmoothLodLevel).ToList())
                    {
                        _retiring.Remove(coord);
                        _provider.UnloadChunk(coord);
                    }
                }
            }

            var target = new HashSet<ChunkCoord>();
            for (int level = 1; level <= rings.Levels; level++)
            {
                var ring = LodRing.Calculate(level, player, rings.Horizontal[level - 1], rings.Vertical[level - 1],
                    rings.Horizontal[level], rings.Vertical[level]);
                // Request every target chunk, inner levels first (the Background queue is FIFO): the provider skips
                // loaded or pending ones, and this also repairs the rings after "Unload All Chunks" cleared the provider.
                foreach (var coord in ring)
                {
                    if (Volatile.Read(ref _stopping)) break;
                    _provider.RequestChunkInBackground(coord);
                }
                target.UnionWith(ring);
            }
            lock (_gate)
            {
                if (_stopping) { _running = false; return; }
                long now = Environment.TickCount64;
                foreach (var coord in _active)
                {
                    if (target.Contains(coord)) continue;
                    // Inner edge: the level below takes over, so keep drawing this chunk until it has.
                    if (coord.LodLevel <= rings.Levels && LodRing.CoveredByInner(coord, player,
                            rings.Horizontal[coord.LodLevel - 1], rings.Vertical[coord.LodLevel - 1]))
                        _retiring.TryAdd(coord, now);
                    else _provider.UnloadChunk(coord);
                }
                foreach (var coord in target) _retiring.Remove(coord);
                _active = target;
                _applied = rings;
            }
        }
    }

    /// <summary>
    /// Unloads retiring chunks whose children are all resident, that the level below no longer covers (the player
    /// turned back), or that waited longer than <see cref="RetireTimeout"/>. Call once per frame; cheap when nothing
    /// is retiring.
    /// </summary>
    public void ReleaseCovered()
    {
        lock (_gate)
        {
            if (_retiring.Count == 0 || _stopping) return;
            var loaded = _provider.LoadedChunks;
            long now = Environment.TickCount64, timeout = (long)RetireTimeout.TotalMilliseconds;
            var rings = RingsFor(_settings, _target);
            List<ChunkCoord>? done = null;
            foreach (var (coord, since) in _retiring)
            {
                int level = coord.LodLevel;
                if (now - since >= timeout || level > rings.Levels || LodRing.ChildrenResident(coord, loaded) ||
                    !LodRing.CoveredByInner(coord, _target, rings.Horizontal[level - 1], rings.Vertical[level - 1]))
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
