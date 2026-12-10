namespace EdwinCraft.Networking;

/// <summary>
/// Ports, limits and deadlines for one network endpoint (server or client). Checked once by <see cref="Validate"/>;
/// kept apart from the game's render and window settings.
/// </summary>
public sealed record NetworkOptions
{
    /// <summary>Default UDP port of a server.</summary>
    public const int DefaultPort = 25570;

    public int Port { get; init; } = DefaultPort;
    /// <summary>Most players a server admits at once (the first playable target is 2-8).</summary>
    public int MaxPlayers { get; init; } = 8;
    /// <summary>Seconds a client may take from the transport connection to a finished handshake.</summary>
    public double HandshakeTimeoutSeconds { get; init; } = 10;
    /// <summary>Seconds a client waits for the transport connection.</summary>
    public double ConnectTimeoutSeconds { get; init; } = 10;
    /// <summary>Largest application message in bytes; bigger payloads are refused before sending.</summary>
    public int MaxMessageBytes { get; init; } = 64 * 1024;
    /// <summary>Most reliable packets waiting per peer and channel before sends report backpressure.</summary>
    public int MaxQueuedPacketsPerChannel { get; init; } = 512;
    /// <summary>Transport-level disconnect timeout in milliseconds.</summary>
    public int DisconnectTimeoutMilliseconds { get; init; } = 5000;

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> naming the first invalid value; returns this.</summary>
    public NetworkOptions Validate()
    {
        if (Port is < 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(Port), Port, "0..65535 (0 = any free port)");
        if (MaxPlayers is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(MaxPlayers), MaxPlayers, "1..64");
        if (!(HandshakeTimeoutSeconds > 0)) throw new ArgumentOutOfRangeException(nameof(HandshakeTimeoutSeconds), HandshakeTimeoutSeconds, "> 0");
        if (!(ConnectTimeoutSeconds > 0)) throw new ArgumentOutOfRangeException(nameof(ConnectTimeoutSeconds), ConnectTimeoutSeconds, "> 0");
        if (MaxMessageBytes is < 256 or > Protocol.MaxMessageBytes)
            throw new ArgumentOutOfRangeException(nameof(MaxMessageBytes), MaxMessageBytes, $"256..{Protocol.MaxMessageBytes}");
        if (MaxQueuedPacketsPerChannel < 1) throw new ArgumentOutOfRangeException(nameof(MaxQueuedPacketsPerChannel), MaxQueuedPacketsPerChannel, ">= 1");
        if (DisconnectTimeoutMilliseconds < 500) throw new ArgumentOutOfRangeException(nameof(DisconnectTimeoutMilliseconds), DisconnectTimeoutMilliseconds, ">= 500");
        return this;
    }
}
