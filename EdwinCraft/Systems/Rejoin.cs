using EdwinCraft.Networking;

namespace EdwinCraft.Systems;

/// <summary>A server connection that ended while playing: where, and what the server said at the end (null: nothing, it was cut off).</summary>
public sealed record LostConnection(string Server, GoodbyeReason? Goodbye)
{
    /// <summary>Set by the game that lost its connection, taken by the start menu it goes back to.</summary>
    public static LostConnection? Last { get; set; }

    /// <summary>
    /// Whether joining again by itself makes sense: after a cut or a restart of the server, but not against its will, and
    /// not when the player went on in another game (the two would push each other out forever).
    /// </summary>
    public bool MayRejoin => Goodbye is null or GoodbyeReason.Stopping or GoodbyeReason.TooSlow;
}

/// <summary>When to try again to reach a server that was lost: every few seconds, for a few minutes.</summary>
public sealed class Rejoin(double now)
{
    public const double SecondsBetween = 3, SecondsInAll = 300;

    private double _next = now + SecondsBetween;

    public bool GivenUp(double at) => at > now + SecondsInAll;

    /// <summary>True when it is time for the next try; the time to the one after counts from its <see cref="Failed"/>.</summary>
    public bool Due(double at) => at >= _next && !GivenUp(at);

    public void Failed(double at) => _next = at + SecondsBetween;
}
