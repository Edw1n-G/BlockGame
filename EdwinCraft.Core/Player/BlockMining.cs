namespace EdwinCraft.Core.Player;

/// <summary>
/// Breaking a block takes time while walking: holding the break button on the same block fills
/// <see cref="Progress"/> from 0 to 1 over <see cref="BreakSeconds"/>. Looking at another block or
/// letting go starts over. Pure logic; the caller breaks the block when <see cref="Update"/> returns true.
/// </summary>
public sealed class BlockMining
{
    /// <summary>Seconds per point of block hardness (stone 2 → 1.5 s, dirt 1 → 0.75 s, leaves 0.2 → 0.15 s).</summary>
    public const float SecondsPerHardness = 0.75f;
    /// <summary>Even the softest block takes a moment, so a held button doesn't mow through leaves every frame.</summary>
    public const float MinBreakSeconds = 0.1f;

    public static float BreakSeconds(float hardness) =>
        float.IsFinite(hardness) ? MathF.Max(MinBreakSeconds, hardness * SecondsPerHardness) : MinBreakSeconds;

    /// <summary>The block being mined; null when nothing is.</summary>
    public (int X, int Y, int Z)? Target { get; private set; }
    /// <summary>0..1 while mining <see cref="Target"/>; 0 otherwise.</summary>
    public float Progress { get; private set; }

    /// <summary>
    /// Advances mining. <paramref name="target"/> is the aimed block (null for none), <paramref name="hardness"/> its hardness
    /// and <paramref name="holding"/> whether the break button is held. Returns true once the block should break; mining then
    /// starts over, so a still-held button keeps digging into the next block.
    /// </summary>
    public bool Update(float seconds, (int X, int Y, int Z)? target, float hardness, bool holding)
    {
        if (!holding || target == null)
        {
            Cancel();
            return false;
        }
        if (target != Target)
        {
            Target = target;
            Progress = 0;
        }
        Progress += MathF.Max(0, seconds) / BreakSeconds(hardness);
        if (Progress < 1) return false;
        Cancel();
        return true;
    }

    public void Cancel()
    {
        Target = null;
        Progress = 0;
    }
}
