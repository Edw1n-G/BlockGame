using System.Diagnostics;

namespace EdwinCraft.Window;

/// <summary>
/// Paces the window loop to the frame cap when VSync is off; with VSync on, buffer swaps pace the loop.
/// </summary>
/// <remarks>
/// The game runs one update and one render per loop pass, so movement and mouse look advance every
/// drawn frame. Silk's own caps do not fit that: its update rate fires on the first frame after each
/// period, which at 100-240 fps moves the camera only on every 2nd to 5th frame (and unevenly at
/// 120 fps), and its frame cap skips passes instead of waiting. Deadlines advance by whole periods, so
/// frames stay evenly spaced; after a long frame the schedule restarts instead of rendering a burst.
/// </remarks>
public sealed class FramePacer
{
    private readonly Func<long> _now;
    private readonly long _frequency;
    private readonly Action<long> _wait;
    private long _deadline;
    private bool _scheduled;

    /// <param name="now">Clock in ticks; defaults to <see cref="Stopwatch.GetTimestamp"/>.</param>
    /// <param name="frequency">Clock ticks per second.</param>
    /// <param name="wait">Waits until the given tick; defaults to yielding the thread (no coarse sleeps, which overshoot by milliseconds on Windows).</param>
    public FramePacer(Func<long>? now = null, long? frequency = null, Action<long>? wait = null)
    {
        _now = now ?? Stopwatch.GetTimestamp;
        _frequency = frequency ?? Stopwatch.Frequency;
        _wait = wait ?? YieldUntil;
    }

    /// <summary>Frames per second when VSync is off; 0 or less runs uncapped.</summary>
    public int CapHz { get; set; }

    /// <summary>While true the cap is not applied: the swap waits for the display.</summary>
    public bool VSync { get; set; }

    /// <summary>Clock ticks spent waiting since the start.</summary>
    public long WaitedTicks { get; private set; }

    /// <summary>Waits until the next frame is due. Call once at the start of each loop pass.</summary>
    public void WaitForNextFrame()
    {
        if (VSync || CapHz <= 0)
        {
            _scheduled = false;
            return;
        }
        long period = _frequency / CapHz;
        long now = _now();
        // First frame, or more than a whole period late: start a new schedule from now.
        if (!_scheduled || now - _deadline > period)
        {
            _deadline = now;
            _scheduled = true;
        }
        if (now < _deadline)
        {
            _wait(_deadline);
            WaitedTicks += _now() - now;
        }
        _deadline += period;
    }

    private void YieldUntil(long deadline)
    {
        while (_now() < deadline) Thread.Yield();
    }
}
