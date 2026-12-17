using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Punching: the break button hits an NPC or another player under the crosshair within <see cref="Reach"/> (an
/// <see cref="IAimTarget"/>, so a nearer block or tree is hit instead). NPCs are hit here at once: knocked back, flash
/// red, run away, and fall over after <see cref="Npc.MaxHealth"/> hits (they get up again). Other players are hit
/// through the server (<see cref="Multiplayer.SendHit"/>), which checks reach and rate and knocks them back. The
/// player's figure plays the punch clip. Works in walking and flying mode alike.
/// </summary>
public sealed class Combat : IAimTarget, IGameSystem
{
    /// <summary>Punch reach in blocks (shorter than the block reach).</summary>
    public const float Reach = 3.5f;
    /// <summary>Seconds between punches while the button is held.</summary>
    public const float Cooldown = 0.45f;
    /// <summary>Damage of one punch on an NPC (hits).</summary>
    public const float NpcDamage = 1f;
    /// <summary>Half the width of the box a punch must hit around a character.</summary>
    public const float HitHalfWidth = 0.4f;
    public const string PunchSound = "punch";

    private readonly PlayerCharacter _player;
    private readonly CharacterCast _cast;
    private readonly Func<Multiplayer?> _multiplayer;
    private readonly Action<Vector3, string>? _playSound;

    public Combat(PlayerCharacter player, CharacterCast cast, Func<Multiplayer?> multiplayer, Action<Vector3, string>? playSound)
    {
        _player = player;
        _cast = cast;
        _multiplayer = multiplayer;
        _playSound = playSound;
        player.AimTargets.Add(this);
        var mp = multiplayer();
        if (mp != null) mp.PlayerHit += OnPlayerHit;
    }

    /// <summary>Punches thrown and landed this session (for the overlay and tests).</summary>
    public int Landed { get; private set; }

    public AimHit? Aim(Vector3 eye, Vector3 direction, float maxDistance)
    {
        float limit = MathF.Min(maxDistance, Reach);
        float best = float.MaxValue;
        Action<bool>? act = null;
        long key = 0;
        string? label = null;
        foreach (var entity in _cast.Entities.All)
        {
            if (entity is not Npc npc || npc.KnockedOut) continue;
            if (Hit(eye, direction, npc.Body.Position, limit) is { } t && t < best)
            {
                best = t;
                key = 1L << 40 | (uint)npc.Id;
                label = $"NPC, {npc.Health}/{Npc.MaxHealth} health";
                act = _ => PunchNpc(npc, eye);
            }
        }
        if (_multiplayer() is { } mp)
            foreach (var (id, feet) in _cast.RemoteFeet)
            {
                if (Hit(eye, direction, feet, limit) is { } t && t < best)
                {
                    best = t;
                    key = 2L << 40 | (uint)id;
                    label = $"player {id}";
                    int target = id;
                    act = _ => PunchPlayer(mp, target, feet);
                }
            }
        return act == null ? null : new AimHit(best, key, 0, act, Cooldown, label);
    }

    // Ray against a character's box (feet centre, body height); returns the entry distance.
    private static float? Hit(Vector3 eye, Vector3 dir, Vector3 feet, float limit)
    {
        var min = feet - new Vector3(HitHalfWidth, 0, HitHalfWidth);
        var max = feet + new Vector3(HitHalfWidth, PlayerBody.Height + 0.1f, HitHalfWidth);
        float tMin = 0, tMax = limit;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = axis == 0 ? eye.X : axis == 1 ? eye.Y : eye.Z;
            float d = axis == 0 ? dir.X : axis == 1 ? dir.Y : dir.Z;
            float lo = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
            float hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
            if (MathF.Abs(d) < 1e-8f) { if (o < lo || o > hi) return null; continue; }
            float t1 = (lo - o) / d, t2 = (hi - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return null;
        }
        return tMin;
    }

    private void PunchNpc(Npc npc, Vector3 eye)
    {
        _cast.Punch();
        if (!npc.Hit(eye, NpcDamage)) return;
        Landed++;
        _playSound?.Invoke(npc.Body.Position + new Vector3(0, 1.2f, 0), PunchSound);
        // The first punch and the knock-out make it call out.
        if (npc.KnockedOut || npc.Health == Npc.MaxHealth - 1)
            _playSound?.Invoke(npc.Body.Position + new Vector3(0, 1.5f, 0),
                npc.Animator.Model.Npc.Voice ?? EdwinCraft.Audio.SoundLibrary.Voice(npc.Animator.Model.Name));
    }

    private void PunchPlayer(Multiplayer mp, int target, Vector3 feet)
    {
        _cast.Punch();
        mp.SendHit(target);
        _playSound?.Invoke(feet + new Vector3(0, 1.2f, 0), PunchSound);
    }

    private void OnPlayerHit(int attacker, int target, float damage)
    {
        if (target == _multiplayer()?.PlayerId) _playSound?.Invoke(_player.Camera.Position, PunchSound);
        else if (attacker == _multiplayer()?.PlayerId) Landed++;
    }

    public void Exit()
    {
        _player.AimTargets.Remove(this);
        if (_multiplayer() is { } mp) mp.PlayerHit -= OnPlayerHit;
    }
}
