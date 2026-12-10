namespace EdwinCraft.Core.Common;

/// <summary>
/// Fixed-rate simulation tick, independent of the frame rate. The camera, input and visuals advance
/// every drawn frame; work that must not depend on the frame rate (world simulation, autosave and,
/// later, syncing player movement with a server) runs a whole number of fixed steps per frame.
/// </summary>
public sealed class FixedTick
{
    private double _accumulated;

    /// <param name="hz">Ticks per second.</param>
    /// <param name="maxStepsPerFrame">After a long hitch, at most this many steps run in one frame and the rest of the backlog is dropped, so a slow frame cannot snowball.</param>
    public FixedTick(double hz, int maxStepsPerFrame = 5)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxStepsPerFrame);
        StepSeconds = 1 / hz;
        MaxStepsPerFrame = maxStepsPerFrame;
    }

    /// <summary>Length of one tick in seconds.</summary>
    public double StepSeconds { get; }
    public int MaxStepsPerFrame { get; }

    /// <summary>Fraction (0..1) of the next tick already elapsed; for interpolating ticked state when drawing.</summary>
    public double Alpha => _accumulated / StepSeconds;

    /// <summary>Adds a frame's time and returns how many fixed steps to run now.</summary>
    public int Advance(double frameSeconds)
    {
        if (frameSeconds > 0) _accumulated += frameSeconds;
        int steps = (int)(_accumulated / StepSeconds);
        if (steps > MaxStepsPerFrame)
        {
            steps = MaxStepsPerFrame;
            _accumulated = 0;
        }
        else _accumulated -= steps * StepSeconds;
        return steps;
    }
}
