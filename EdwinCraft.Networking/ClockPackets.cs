namespace EdwinCraft.Networking;

/// <summary>Server → client: the world's clocks, sent on joining, every few seconds and right after a night was slept through.</summary>
/// <param name="TimeOfDay">Time of day in [0, 1).</param>
/// <param name="WeatherSeconds">Seconds on the weather clock.</param>
/// <param name="DayLengthSeconds">Real seconds of one day on the server.</param>
public sealed record WorldClockPacket(uint ConnectionGeneration, float TimeOfDay, double WeatherSeconds, float DayLengthSeconds) : Packet
{
    public override PacketId Id => PacketId.WorldClock;
}

/// <summary>Client → server: the player lies down in a bed (see <see cref="ServerClock"/>).</summary>
public sealed record SleepPacket(uint ConnectionGeneration) : Packet
{
    public override PacketId Id => PacketId.Sleep;
}
