namespace EdwinCraft.Core.Player;

/// <summary>
/// What a player did in one world. The play time counts always, everything else only while walking, where it takes effort.
/// </summary>
public sealed class PlayerStats
{
    /// <summary>A longer way in one step was no walking (respawn, teleport), in blocks.</summary>
    private const double LongestStep = 5;

    public double PlaySeconds { get; set; }
    /// <summary>Play time since the player last died.</summary>
    public double SecondsAlive { get; set; }
    /// <summary>Way over the ground in blocks; climbing and falling do not count.</summary>
    public double Distance { get; set; }
    public long BlocksBroken { get; set; }
    public long BlocksPlaced { get; set; }
    public long Eaten { get; set; }
    public long Deaths { get; set; }

    /// <summary>Counts a step of the player along X and Z.</summary>
    public void AddStep(double x, double z)
    {
        double step = Math.Sqrt(x * x + z * z);
        if (step <= LongestStep) Distance += step;
    }
}
