using EdwinCraft.Networking;

namespace EdwinCraft.Systems;

/// <summary>
/// Keeps what the player has (inventory, health, bed) on the server: takes over what the server kept when joining, then
/// reports every change. Nothing is reported before the server's answer, or an empty new game would replace it.
/// </summary>
/// <param name="capture">What the player has now.</param>
/// <param name="restore">Gives the player what the server kept.</param>
/// <param name="send">Sends to the server; false when that did not work.</param>
public sealed class BelongingsSync(Func<Belongings> capture, Action<Belongings> restore, Func<Belongings, bool> send) : IGameFeature
{
    public static int Order => 20;
    public static bool Essential => true;

    public static IGameSystem? Create(GameWorld game)
    {
        if (game.Multiplayer is not { } server) return null;
        var belongings = new BelongingsSync(game.Player.CaptureBelongings, game.Player.RestoreBelongings, server.SendBelongings);
        server.BelongingsReceived += belongings.OnAnswer;
        return belongings;
    }

    /// <summary>Seconds between two looks for changes: short, because a change made right before a crash is lost.</summary>
    public const float CheckSeconds = 0.2f;

    private bool _answered;
    private Belongings? _known;
    private float _sinceCheck;

    public void OnAnswer(BelongingsPacket packet)
    {
        if (packet.Belongings is { } kept) restore(kept);
        _answered = true;
        // Compared with what the server has, not with what became of it here: blocks this game no longer knows are gone.
        _known = packet.Belongings;
    }

    public void Update(float seconds)
    {
        _sinceCheck += seconds;
        if (_sinceCheck < CheckSeconds) return;
        _sinceCheck = 0;
        Report();
    }

    private void Report()
    {
        if (!_answered) return;
        var now = capture();
        if (!now.Same(_known) && send(now)) _known = now;
    }

    public void Exit() => Report();
}
