namespace EdwinCraft.Networking;

/// <summary>
/// How far behind the server others are shown, in ticks. Between two snapshots there is something to blend; when one is
/// late or lost, the figures would stop and then jump. So the delay follows the longest recent wait for a snapshot: short
/// on a good connection, longer on a bad one. It only changes slowly, which shows as slightly faster or slower movement.
/// </summary>
internal sealed class PlaybackDelay(double minimum)
{
    /// <summary>Longest delay (half a second at 60 Hz): after a longer gap, standing still is better than showing the past.</summary>
    public const double Maximum = 30;
    /// <summary>Ticks added to the longest wait.</summary>
    private const double Margin = 1;
    /// <summary>How much of the longest wait is forgotten per tick: one tick in about six seconds.</summary>
    private const double Forget = 0.003;
    /// <summary>Change of the delay per tick.</summary>
    private const double Rate = 0.1;
    /// <summary>A step longer than this is this game's own pause (loading), not the network's.</summary>
    private const double Pause = 15;

    private double _longest;

    public double Ticks { get; private set; } = minimum;

    /// <param name="age">Ticks since the server made the newest snapshot, as this client's clock has it.</param>
    /// <param name="elapsed">Ticks since the last call.</param>
    public void Update(double age, double elapsed)
    {
        if (elapsed is <= 0 or > Pause) return;
        _longest = Math.Max(Math.Min(age, Maximum), _longest - elapsed * Forget);
        double wanted = Math.Clamp(_longest + Margin, minimum, Maximum);
        Ticks = Math.Clamp(wanted, Ticks - elapsed * Rate, Ticks + elapsed * Rate);
    }
}
