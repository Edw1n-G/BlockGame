using System.Numerics;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's NPCs on a client. Snapshots are kept per NPC and <see cref="States"/> shows them
/// at least <see cref="InterpolationDelayTicks"/> behind the server (see <see cref="PlaybackDelay"/>), blended between two snapshots and held at the newest when
/// one is late. Owner-thread only.
/// </summary>
public sealed class ClientNpcs
{
    /// <summary>One snapshot interval and some room for late packets.</summary>
    public const double InterpolationDelayTicks = ServerNpcs.SnapshotEveryTicks + 4;
    /// <summary>Snapshots kept per NPC.</summary>
    private const int History = 9;
    /// <summary>A longer way between two snapshots is a jump, not a walk.</summary>
    private const float MaxStep = 8;

    private readonly Dictionary<int, List<(uint Tick, WireNpc State)>> _npcs = [];
    private readonly Dictionary<int, ulong> _homes = [];
    private IReadOnlyList<string>? _kinds;
    private uint? _newest;
    private readonly PlaybackDelay _delay = new(InterpolationDelayTicks);
    private (uint Tick, double Since)? _last;

    /// <summary>Whether the server has said that it moves the NPCs; then the client must not have its own.</summary>
    public bool Active => _kinds != null;

    /// <summary>Takes in a packet; false when it is not about NPCs. Packets of older connections never get here.</summary>
    public bool OnPacket(Packet packet)
    {
        switch (packet)
        {
            case NpcKindsPacket kinds:
                _kinds = kinds.Names;
                return true;
            case NpcHomesPacket packetOfHomes:
                foreach (var (npc, house) in packetOfHomes.Homes) _homes[npc] = house;
                return true;
            case NpcSnapshotPacket snapshot:
                Remember(snapshot);
                return true;
            default:
                return false;
        }
    }

    private void Remember(NpcSnapshotPacket snapshot)
    {
        if (_newest is { } newest && !Sequence.After(snapshot.ServerTick, newest)) return;
        _newest = snapshot.ServerTick;
        var seen = new HashSet<int>();
        foreach (var npc in snapshot.Npcs)
        {
            seen.Add(npc.Id);
            if (!_npcs.TryGetValue(npc.Id, out var history)) _npcs[npc.Id] = history = [];
            if (history.Count > 0 && Vector3.Distance(history[^1].State.Feet, npc.Feet) > MaxStep) history.Clear();
            history.Add((snapshot.ServerTick, npc));
            if (history.Count > History) history.RemoveAt(0);
        }
        foreach (int gone in _npcs.Keys.Where(id => !seen.Contains(id)).ToList()) _npcs.Remove(gone);
    }

    /// <summary>Every NPC as it is shown now.</summary>
    /// <param name="tick">A server tick, and <paramref name="ticksSince"/> how long ago it was (see <see cref="ClientPlayers.TicksSinceNewest"/>).</param>
    public IEnumerable<NpcState> States(uint tick, double ticksSince)
    {
        if (_kinds == null) yield break;
        if (_newest is { } newest && _last is { } last)
            _delay.Update(ticksSince - Sequence.Distance(newest, tick), Sequence.Distance(tick, last.Tick) + ticksSince - last.Since);
        _last = (tick, ticksSince);
        double shown = ticksSince - _delay.Ticks;
        foreach (var history in _npcs.Values)
        {
            var npc = Sample(history, tick, shown);
            if (npc.Kind < _kinds.Count) yield return new NpcState(npc.Id, _kinds[npc.Kind], npc.Feet, npc.Yaw, npc.Action, npc.Health, npc.KnockedOut, npc.HasProduct,
                _homes.TryGetValue(npc.Id, out ulong house) ? house : null);
        }
    }

    // Ticks are taken relative to a given one, so that their wraparound does not matter.
    private static WireNpc Sample(List<(uint Tick, WireNpc State)> history, uint tick, double shown)
    {
        for (int i = history.Count - 1; i >= 0; i--)
        {
            double at = Sequence.Distance(history[i].Tick, tick);
            if (shown < at) continue;
            if (i == history.Count - 1) return history[i].State;
            var (from, to) = (history[i].State, history[i + 1].State);
            float f = (float)((shown - at) / (Sequence.Distance(history[i + 1].Tick, tick) - at));
            return to with { Feet = Vector3.Lerp(from.Feet, to.Feet, f), Yaw = from.Yaw + Npc.AngleDifference(from.Yaw, to.Yaw) * f };
        }
        return history[0].State;
    }
}
