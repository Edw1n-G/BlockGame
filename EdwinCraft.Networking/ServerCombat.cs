using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's authority over punches between players (<see cref="ServerNpcs"/> uses its checks for punches on NPCs). A hit counts when the target exists, the attacker's eyes are
/// within <see cref="MaxHitReach"/> of the target's body and the attacker waited <see cref="Cooldown"/> since the last
/// punch. A counted hit knocks the target back in the server simulation and goes out to everyone
/// (<see cref="PlayerHitPacket"/>). Owner-thread only.
/// </summary>
public sealed class ServerCombat
{
    /// <summary>Furthest the target's body centre may be from the attacker's eyes (the client reach plus lag room).</summary>
    public const float MaxHitReach = 4.5f;
    /// <summary>Seconds between counted punches of one attacker.</summary>
    public const float Cooldown = 0.35f;
    /// <summary>Health points a punch takes (half a heart is 1).</summary>
    public const float Damage = 2f;
    /// <summary>How far a hit shoves the target (blocks) and how fast it lifts it (blocks per second).</summary>
    public const float Knockback = 0.9f, Lift = 5f;

    private readonly ServerPlayers _players;
    private readonly Dictionary<int, double> _lastHit = new();
    private readonly List<(int Attacker, int Target)> _hits = new();
    private double _now;

    public ServerCombat(ServerPlayers players) => _players = players;

    public long Rejected { get; private set; }

    public void Advance(double seconds) => _now += Math.Max(0, seconds);

    public void Admit(ConnectedPlayer sender, HitPacket packet)
    {
        if (sender.ConnectionGeneration != packet.ConnectionGeneration) return;
        if (packet.TargetId == sender.PlayerId || _players.StateOf(sender.PlayerId) is not { } attacker
            || _players.StateOf(packet.TargetId) is not { } target)
        {
            Rejected++;
            return;
        }
        var feet = WorldWrap.NearestImage(target.Feet, attacker.Feet);
        var center = feet + new Vector3(0, 0.9f, 0);
        if (!Lands(sender.PlayerId, attacker.Eye, center)) return;
        var away = new Vector3(feet.X - attacker.Feet.X, 0, feet.Z - attacker.Feet.Z);
        away = away.LengthSquared() > 1e-6f ? Vector3.Normalize(away) : Vector3.UnitX;
        _players.Push(packet.TargetId, away * Knockback, Lift);
        _hits.Add((sender.PlayerId, packet.TargetId));
    }

    /// <summary>Whether a punch at <paramref name="target"/> counts: near enough, and not too soon after the attacker's last one.</summary>
    /// <param name="size">How far the target's body reaches beyond a person's.</param>
    internal bool Lands(int attacker, Vector3 eye, Vector3 target, float size = 0)
    {
        bool rested = !_lastHit.TryGetValue(attacker, out double last) || _now - last >= Cooldown - 1e-6;
        if (Vector3.Distance(eye, WorldWrap.NearestImage(target, eye)) > MaxHitReach + size || !rested)
        {
            Rejected++;
            return false;
        }
        _lastHit[attacker] = _now;
        return true;
    }

    public void Remove(int playerId) => _lastHit.Remove(playerId);

    /// <summary>Hits counted since the last call (attacker, target).</summary>
    public List<(int Attacker, int Target)> Drain()
    {
        var hits = new List<(int, int)>(_hits);
        _hits.Clear();
        return hits;
    }
}
