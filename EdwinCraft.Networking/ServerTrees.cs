using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// Relays tree changes between players. The server does not grow trees itself (every client places the same forest
/// from the seed, and <see cref="Core.Vegetation.SharedTrunks"/> stops bodies on both sides); it checks that a change is near the sender (<see cref="MaxReach"/>) and under the rate limit, keeps
/// it for players who join later and sends it to everyone, the sender included. The dedicated server saves
/// <see cref="History"/> and gives it back with <see cref="Restore"/>. Owner-thread only.
/// </summary>
public sealed class ServerTrees
{
    /// <summary>Furthest a tree's base column may be from the sender's eyes, horizontally (a tall tree's crown is cut far above its base).</summary>
    public const float MaxReach = 16f;
    public const float EventsPerSecond = 20f, EventBurst = 40f;
    /// <summary>Most changes kept for joiners; the oldest go first.</summary>
    public const int MaxHistory = 200_000;

    private readonly Func<int, PlayerSimState?> _stateOf;
    private readonly List<TreeEvent> _history = new();
    // The changes since the last planting, per tree column.
    private readonly Dictionary<(int X, int Z), HashSet<TreeEvent>> _known = new();
    private readonly List<TreeEvent> _accepted = new();
    private readonly Dictionary<int, (float Tokens, double At)> _buckets = new();
    private double _now;
    // When the planted trees that still stand were planted.
    private readonly Dictionary<(int X, int Y, int Z), double> _plantedAt = new();
    // Fruit that is off its tree, in the order it was picked, with the time it is back; all wait equally long.
    private readonly Dictionary<TreeEvent, double> _picked = new();
    private readonly Queue<TreeEvent> _regrowing = new();

    public ServerTrees(Func<int, PlayerSimState?> stateOf) => _stateOf = stateOf;

    public int Count => _history.Count;
    /// <summary>Every kept change, oldest first.</summary>
    public IReadOnlyList<TreeEvent> History => _history;
    public long Rejected { get; private set; }

    /// <summary>Raised for every change that is kept, restored ones and the ages of trees included.</summary>
    public event Action<TreeEvent>? Kept;

    /// <summary>Fruit that is off its tree and how many seconds it still needs, for saving.</summary>
    public IReadOnlyList<(TreeEvent Pick, float Seconds)> Picked => _regrowing.Select(e => (e, (float)Math.Max(0, _picked[e] - _now))).ToList();

    public void Advance(double seconds)
    {
        _now += Math.Max(0, seconds);
        while (_regrowing.TryPeek(out var pick) && _picked[pick] <= _now)
        {
            _regrowing.Dequeue();
            _picked.Remove(pick);
            _accepted.Add(pick with { Kind = TreeEventKind.Regrow });
        }
    }

    public void Admit(ConnectedPlayer sender, TreeEditsPacket packet)
    {
        if (sender.ConnectionGeneration != packet.ConnectionGeneration || _stateOf(sender.PlayerId) is not { } state) return;
        var bucket = _buckets.TryGetValue(sender.PlayerId, out var b) ? b : (EventBurst, _now);
        float tokens = Math.Min(EventBurst, bucket.Item1 + (float)(_now - bucket.Item2) * EventsPerSecond);
        foreach (var e in packet.Events)
        {
            var there = WorldWrap.NearestImage(new Vector3(e.X + 0.5f, 0, e.Z + 0.5f), state.Eye);
            float distance = new Vector2(there.X - state.Eye.X, there.Z - state.Eye.Z).Length();
            if (distance > MaxReach || tokens < 1 || e.Kind is TreeEventKind.Regrow or TreeEventKind.Age) { Rejected++; continue; }
            tokens -= 1;
            if (e.Kind == TreeEventKind.Pick ? Pick(e, Core.Vegetation.Forest.FruitSeconds) : Keep(e)) _accepted.Add(e);
        }
        _buckets[sender.PlayerId] = (tokens, _now);
    }

    /// <summary>The planted trees that still stand and how many seconds ago they were planted.</summary>
    public IReadOnlyList<TreeEvent> Ages => _plantedAt.Select(p => new TreeEvent(TreeEventKind.Age, p.Key.X, p.Key.Y, p.Key.Z, (uint)(_now - p.Value))).ToList();

    /// <summary>Takes back <see cref="Ages"/> from before a restart, after the history.</summary>
    public void RestoreAges(IEnumerable<TreeEvent> ages)
    {
        foreach (var e in ages)
        {
            if (!_plantedAt.ContainsKey((e.X, e.Y, e.Z))) continue;
            _plantedAt[(e.X, e.Y, e.Z)] = _now - e.Value;
            Kept?.Invoke(e);
        }
    }

    /// <summary>Takes back changes from before a restart, oldest first; joining players get them, nobody else does.</summary>
    public void Restore(IEnumerable<TreeEvent> events)
    {
        foreach (var e in events) Keep(e);
    }

    /// <summary>Takes back <see cref="Picked"/> from before a restart.</summary>
    public void RestorePicked(IEnumerable<(TreeEvent Pick, float Seconds)> picked)
    {
        foreach (var (pick, seconds) in picked.OrderBy(p => p.Seconds)) Pick(pick, Math.Clamp(seconds, 0, Core.Vegetation.Forest.FruitSeconds));
    }

    // Not part of the history: fruit comes back, so it would only grow. False when it is already gone (two players picked it).
    private bool Pick(TreeEvent e, float seconds)
    {
        if (!_picked.TryAdd(e, _now + seconds)) return false;
        _regrowing.Enqueue(e);
        return true;
    }

    /// <summary>False when it already happened (two players cut the same branch).</summary>
    private bool Keep(TreeEvent e)
    {
        var column = (e.X, e.Z);
        if (!_known.TryGetValue(column, out var known)) _known[column] = known = new();
        if (!known.Add(e)) return false;
        if (e.Kind == TreeEventKind.Plant)
        {
            // A new tree stands here: the same cuts can happen again.
            known.Clear();
            known.Add(e);
            _plantedAt[(e.X, e.Y, e.Z)] = _now;
        }
        else if (e.Value == 0) _plantedAt.Remove((e.X, e.Y, e.Z));
        _history.Add(e);
        Kept?.Invoke(e);
        if (_history.Count > MaxHistory)
        {
            var oldest = _history[0];
            _history.RemoveAt(0);
            if (oldest.Kind == TreeEventKind.Plant) _plantedAt.Remove((oldest.X, oldest.Y, oldest.Z));
            if (_known.TryGetValue((oldest.X, oldest.Z), out var old) && old.Remove(oldest) && old.Count == 0) _known.Remove((oldest.X, oldest.Z));
        }
        return true;
    }

    public void Remove(int playerId) => _buckets.Remove(playerId);

    /// <summary>Every kept change, in packets, for a player who just joined.</summary>
    public IEnumerable<TreeChangesPacket> Backlog(ConnectedPlayer player) => Packets(player.ConnectionGeneration, _history.Concat(Ages).Concat(_regrowing));

    /// <summary>Changes accepted since the last call.</summary>
    public List<TreeEvent> Drain()
    {
        var accepted = new List<TreeEvent>(_accepted);
        _accepted.Clear();
        return accepted;
    }

    public static IEnumerable<TreeChangesPacket> Packets(uint generation, IEnumerable<TreeEvent> events)
    {
        foreach (var chunk in events.Chunk(Protocol.MaxTreeEventsPerPacket))
            yield return new TreeChangesPacket(generation, chunk);
    }
}
