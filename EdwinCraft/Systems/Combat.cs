using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Entities;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Punching: the break button hits an NPC or another player under the crosshair within <see cref="Reach"/> (an
/// <see cref="IAimTarget"/>, so a nearer block or tree is hit instead). NPCs are hit here at once: knocked back, flash
/// red, run away, and fall over after <see cref="Npc.MaxHealth"/> hits (they get up again). Other players, and the NPCs
/// of a server, are hit through the server (<see cref="Multiplayer.SendHit"/>, <see cref="Multiplayer.SendNpcHit"/>),
/// which checks reach and rate and knocks them back. The
/// player's figure plays the punch clip. Works in walking and flying mode alike.
/// </summary>
public sealed class Combat : IAimTarget, IGameFeature
{
    public static int Order => 140;

    public static IGameSystem? Create(GameWorld game)
    {
        var feeding = new Feeding(game.Player, game.Registry, () => game.Multiplayer, game.PlaySound);
        return new Combat(game.Player, game.Characters, () => game.Multiplayer, game.PlaySound)
        {
            UseOf = entity => game.Find<Conversations>()?.UseOf(entity) ?? feeding.UseOf(entity),
            Hurt = entity =>
            {
                game.Find<Villages>()?.Hurt(entity);
                game.Find<Traders>()?.Hurt(entity);
            }
        };
    }

    /// <summary>Punch reach in blocks (shorter than the block reach).</summary>
    public const float Reach = 3.5f;
    /// <summary>Seconds between punches while the button is held.</summary>
    public const float Cooldown = 0.45f;
    /// <summary>Damage of one punch on an NPC (hits).</summary>
    public const float NpcDamage = 1f;
    /// <summary>How far beside a character's body a punch still hits.</summary>
    public const float HitMargin = 0.1f;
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
        if (mp == null) return;
        mp.PlayerHit += OnPlayerHit;
        mp.NpcHit += OnNpcHit;
    }

    /// <summary>What the place button does with a character under the crosshair; null for nothing.</summary>
    public Func<Entity, Action<bool>?>? UseOf { get; init; }

    /// <summary>Told of every character of this game the player hits.</summary>
    public Action<Entity>? Hurt { get; init; }

    /// <summary>Punches thrown and landed this session (for the overlay and tests).</summary>
    public int Landed { get; private set; }

    public AimHit? Aim(Vector3 eye, Vector3 direction, float maxDistance)
    {
        float limit = MathF.Min(maxDistance, Reach);
        float best = float.MaxValue;
        Action<bool>? act = null;
        Entity? aimed = null;
        long key = 0;
        string? label = null;
        foreach (var entity in _cast.Entities.All)
        {
            if (entity.KnockedOut) continue;
            if (entity.Animator.Model.Body.Raycast(eye, direction, entity.Body.Position, entity.Yaw, limit, HitMargin) is { } t && t < best)
            {
                best = t;
                aimed = entity;
                key = 1L << 40 | (uint)entity.Id;
                label = $"NPC, {entity.Health}/{Npc.MaxHealth} health";
                act = _ => PunchNpc(entity, eye);
            }
        }
        if (_multiplayer() is { } mp)
            foreach (var (id, feet) in _cast.RemoteFeet)
            {
                if (CharacterBody.Person.Raycast(eye, direction, feet, 0, limit, HitMargin) is { } t && t < best)
                {
                    best = t;
                    aimed = null;
                    key = 2L << 40 | (uint)id;
                    label = $"player {id}";
                    int target = id;
                    act = _ => PunchPlayer(mp, target, feet);
                }
            }
        return act == null ? null : new AimHit(best, key, 0, act, Cooldown, label, Use: aimed == null ? null : UseOf?.Invoke(aimed));
    }

    private void PunchNpc(Entity npc, Vector3 eye)
    {
        _cast.Punch();
        if (npc is RemoteNpc shared)
        {
            // The server decides; the rest follows when it says that the hit counted.
            _multiplayer()?.SendNpcHit(shared.ServerId);
            return;
        }
        if (!npc.Hit(eye, NpcDamage)) return;
        Landed++;
        Hurt?.Invoke(npc);
        CryOut(npc, npc.Health);
    }

    private void OnNpcHit(int attacker, Entity npc)
    {
        if (attacker == _multiplayer()?.PlayerId) Landed++;
        // Its state still shows the time before the hit.
        CryOut(npc, npc.Health - (int)NpcDamage);
    }

    private void CryOut(Entity npc, int health)
    {
        _playSound?.Invoke(npc.Body.Position + new Vector3(0, 1.2f, 0), PunchSound);
        // The first punch and the knock-out make it call out.
        if (health <= 0 || health == Npc.MaxHealth - 1)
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
        if (_multiplayer() is not { } mp) return;
        mp.PlayerHit -= OnPlayerHit;
        mp.NpcHit -= OnNpcHit;
    }
}
