namespace EdwinCraft.Core.Engine;

/// <summary>
/// Gives memory back to the computer after much of the world was loaded. Loading leaves the heap several times as large as
/// what stays in it, and the runtime keeps that for later. Doing this stops the game for a moment, a tenth of a second or
/// so, therefore it happens once when everything is there and not again before as much was loaded.
/// </summary>
/// <param name="giveBack">What to do then; by default a full collection.</param>
/// <param name="allocated">Bytes the program has asked for since its start.</param>
public sealed class SpareMemory(Action? giveBack = null, Func<long>? allocated = null)
{
    /// <summary>What has to be loaded before it is worth it.</summary>
    public const long LoadedBytes = 512L << 20;
    /// <summary>How long nothing may have been loaded.</summary>
    public const double QuietSeconds = 2;

    private readonly Action _giveBack = giveBack ?? (() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true));
    private readonly Func<long> _allocated = allocated ?? (() => GC.GetTotalAllocatedBytes());
    private double _quiet;
    private long _before;

    /// <summary>To call once per frame.</summary>
    /// <param name="busy">Whether something is still being loaded.</param>
    public void Update(double seconds, bool busy)
    {
        _quiet = busy ? 0 : _quiet + seconds;
        if (_quiet < QuietSeconds) return;
        _quiet = 0;
        if (_allocated() - _before < LoadedBytes) return;
        GiveBack();
    }

    /// <summary>Does it at once, for a moment in which the game stands still anyway.</summary>
    public void GiveBack()
    {
        _giveBack();
        _before = _allocated();
    }
}
