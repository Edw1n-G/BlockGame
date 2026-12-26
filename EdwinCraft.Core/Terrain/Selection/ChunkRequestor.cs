using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>
/// Keeps the chunks around a focus loaded. Runs one background task that turns any number of movements into a move to
/// the newest target; which chunks that means is up to <see cref="ActiveChunkSelection"/>.
/// </summary>
public sealed class ChunkRequestor
{
    private readonly IChunkFocus _focus;
    private readonly IChunkLoader _loader;
    private readonly GameSettings _settings;
    private readonly ActiveChunkSelection _selection;

    // Taken before the selection's lock, never after it.
    private readonly object _gate = new();
    private ChunkCoord _target;
    private bool _isUpdating;
    private Task? _updateTask;
    // Written under the lock, read without it by a running move.
    private volatile bool _stopping;
    private int _resetVersion;
    private int _updateVersion;

    public bool IsUpdating { get { lock (_gate) if (_isUpdating) return true; return _loader.IsBusy; } }
    public Exception? LastUpdateFailure { get; private set; }
    internal Task CurrentUpdate { get { lock (_gate) return _updateTask ?? Task.CompletedTask; } }
    internal ChunkCoord[] SnapshotActiveChunks() => _selection.Snapshot();

    /// <summary>Raised after <see cref="UnloadAllChunks"/> cleared the provider.</summary>
    public event Action? AllChunksUnloaded;

    public ChunkRequestor(IChunkFocus focus, IChunkLoader loader, GameSettings settings)
    {
        _focus = focus;
        _loader = loader;
        _settings = settings;
        _selection = new(loader);
        _focus.OnChunkChanged += LoadAround;
        _settings.OnRenderDistanceChanged += LoadAroundTarget;
    }

    private void LoadAround(ChunkCoord target)
    {
        lock (_gate)
        {
            if (_stopping) return;
            _target = target;
            _updateVersion++;
            if (_isUpdating) return;
            _isUpdating = true;
            _updateTask = Task.Run(MoveUntilCurrent);
        }
    }

    private void LoadAroundTarget()
    {
        ChunkCoord target;
        lock (_gate) target = _target;
        LoadAround(target);
    }

    private void MoveUntilCurrent()
    {
        try
        {
            while (true)
            {
                ChunkCoord target;
                int resetVersion, updateVersion, horizontal, vertical;
                lock (_gate)
                {
                    if (_stopping) { _isUpdating = false; return; }
                    target = _target;
                    resetVersion = _resetVersion; updateVersion = _updateVersion;
                    // On a wrap-around world the selection never reaches around to its own other side.
                    horizontal = WorldWrap.ClampRadius(_settings.RenderDistance, 0); vertical = _settings.VerticalRenderDistance;
                }
                bool Superseded() => _stopping || Volatile.Read(ref _updateVersion) != updateVersion || Volatile.Read(ref _resetVersion) != resetVersion;

                bool committed = Move(target, horizontal, vertical, Superseded);
                lock (_gate)
                {
                    // After a reset the selection stays empty until a newer notification arrives. One that came
                    // between the commit and this lock is handled by another round.
                    if (_stopping || updateVersion == _updateVersion && (committed || resetVersion != _resetVersion))
                    {
                        _isUpdating = false;
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            lock (_gate) { LastUpdateFailure = ex; _isUpdating = false; }
            throw;
        }
    }

    private bool Move(ChunkCoord target, int horizontal, int vertical, Func<bool> superseded)
    {
        bool committed = false;
        try { return committed = _selection.TryMove(target, horizontal, vertical, superseded); }
        finally
        {
            if (committed) _loader.Metrics.SelectionCommitted();
            else _loader.Metrics.SelectionRolledBack();
        }
    }

    /// <summary>Stops accepting updates and waits for the current provider user to exit.</summary>
    public bool Stop(TimeSpan? timeout = null)
    {
        Task? task;
        lock (_gate)
        {
            _stopping = true;
            _focus.OnChunkChanged -= LoadAround;
            _settings.OnRenderDistanceChanged -= LoadAroundTarget;
            task = _updateTask;
        }
        try
        {
            if (task is null || task.Wait(timeout ?? TimeSpan.FromSeconds(10))) return true;
            if (timeout != TimeSpan.Zero)
                Console.Error.WriteLine("[ChunkRequestor] Timed out; provider resources remain alive.");
            return false;
        }
        catch (AggregateException ex)
        {
            LastUpdateFailure = ex.Flatten();
            Console.Error.WriteLine($"[ChunkRequestor] Update failed: {LastUpdateFailure}");
            return true; // The faulted task has exited and no longer uses the provider.
        }
    }

    /// <summary>Unloads everything and requests the area around the focus again (e.g. after the terrain generator changed).</summary>
    public void Reload()
    {
        UnloadAllChunks();
        LoadAroundTarget();
    }

    /// <summary>Unloads the active selection and invalidates its committed region until a newer notification arrives.</summary>
    public void UnloadAllChunks()
    {
        lock (_gate)
        {
            _resetVersion++;
            _selection.Clear();
        }
        AllChunksUnloaded?.Invoke();
    }
}
