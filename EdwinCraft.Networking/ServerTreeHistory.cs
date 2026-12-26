using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Vegetation.Growth;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's <see cref="TreeHistory"/> of trees that grow by rules, the successor of <see cref="ServerTrees"/>. The
/// server puts its own time on every change, so all players work out the same tree from it, and grows no tree itself.
/// Reach and rate limits are those of <see cref="ServerTrees"/>. Owner-thread only.
/// </summary>
/// <param name="clock">The world's clock, the one all players follow (<see cref="ServerClock"/>).</param>
public sealed class ServerTreeHistory(TreeHistory history, WorldClock clock, Func<int, PlayerSimState?> stateOf)
{
    private readonly List<TreeChange> _accepted = [];
    private readonly Dictionary<int, (float Tokens, double At)> _buckets = [];

    public TreeHistory History => history;
    public long Rejected { get; private set; }

    public void Admit(ConnectedPlayer sender, TreeHistoryEditsPacket packet)
    {
        if (sender.ConnectionGeneration != packet.ConnectionGeneration || stateOf(sender.PlayerId) is not { } state) return;
        double now = clock.WeatherSeconds;
        var (tokens, at) = _buckets.GetValueOrDefault(sender.PlayerId, (ServerTrees.EventBurst, now));
        tokens = Math.Min(ServerTrees.EventBurst, tokens + (float)(now - at) * ServerTrees.EventsPerSecond);
        foreach (var change in packet.Changes)
        {
            var away = new Vector2(WorldWrap.Block(change.X - (int)MathF.Floor(state.Eye.X)), WorldWrap.Block(change.Z - (int)MathF.Floor(state.Eye.Z)));
            // Roofs follow from the blocks, which the server knows itself.
            if (tokens < 1 || away.Length() > ServerTrees.MaxReach || change.Kind == TreeChangeKind.Roof) { Rejected++; continue; }
            tokens -= 1;
            Change(change);
        }
        _buckets[sender.PlayerId] = (tokens, now);
    }

    /// <summary>Something happened to a tree just now. False when that changes nothing.</summary>
    public bool Change(TreeChange change)
    {
        if (history.Apply(change with { Time = clock.WeatherSeconds }) is not { } kept) return false;
        _accepted.Add(kept);
        return true;
    }

    public void Remove(int playerId) => _buckets.Remove(playerId);

    /// <summary>The whole history, in packets, for a player who just joined.</summary>
    public IEnumerable<TreeHistoryPacket> Backlog(ConnectedPlayer player) => Packets(player.ConnectionGeneration, history.Changes);

    /// <summary>Changes kept since the last call.</summary>
    public IReadOnlyList<TreeChange> Drain()
    {
        if (_accepted.Count == 0) return [];
        TreeChange[] accepted = [.. _accepted];
        _accepted.Clear();
        return accepted;
    }

    public static IEnumerable<TreeHistoryPacket> Packets(uint generation, IEnumerable<TreeChange> changes) =>
        changes.Chunk(Protocol.MaxTreeEventsPerPacket).Select(chunk => new TreeHistoryPacket(generation, chunk));
}
