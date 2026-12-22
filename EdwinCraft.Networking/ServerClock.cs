using EdwinCraft.Core.Common;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's time of day and weather, which every player follows. A night is skipped once every joined player went
/// to bed within <see cref="SleepSeconds"/>, so one player cannot take the night from the others. Owner-thread only.
/// </summary>
public sealed class ServerClock(WorldClock clock, float dayLengthSeconds)
{
    /// <summary>Seconds between two clock messages. The clients' clocks run on their own in between.</summary>
    public const double SyncSeconds = 5;
    /// <summary>How long a player counts as asleep after using a bed.</summary>
    public const double SleepSeconds = 60;

    private readonly Dictionary<int, double> _sleepingUntil = new();
    private double _now, _nextSync;

    public WorldClock Clock { get; } = clock;

    /// <summary>A player used a bed; by day nothing happens.</summary>
    public void Sleep(ConnectedPlayer player, SleepPacket packet)
    {
        if (packet.ConnectionGeneration == player.ConnectionGeneration && Core.Rules.Sleep.CanSleep(Clock.TimeOfDay))
            _sleepingUntil[player.PlayerId] = _now + SleepSeconds;
    }

    public void Remove(int playerId) => _sleepingUntil.Remove(playerId);

    /// <summary>Lets time pass; true when the clocks should be sent to everyone now.</summary>
    public bool Advance(double seconds, IEnumerable<ConnectedPlayer> players)
    {
        _now += Math.Max(0, seconds);
        Clock.Tick(seconds);
        bool skipped = false;
        if (_sleepingUntil.Count > 0 && players.All(p => _sleepingUntil.TryGetValue(p.PlayerId, out double until) && until > _now))
        {
            Clock.TimeOfDay = Core.Rules.Sleep.TimeAfterSleeping(Clock.TimeOfDay);
            _sleepingUntil.Clear();
            skipped = true;
        }
        if (!skipped && _now < _nextSync) return false;
        _nextSync = _now + SyncSeconds;
        return true;
    }

    public WorldClockPacket PacketFor(ConnectedPlayer player) =>
        new(player.ConnectionGeneration, Clock.TimeOfDay, Clock.WeatherSeconds, dayLengthSeconds);
}
