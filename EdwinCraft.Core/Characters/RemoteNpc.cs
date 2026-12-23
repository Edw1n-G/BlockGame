using System.Numerics;
using EdwinCraft.Core.Entities;

namespace EdwinCraft.Core.Characters;

/// <summary>What a server says about one of its NPCs at one moment. <paramref name="Yaw"/> is in radians.</summary>
public readonly record struct NpcState(int Id, string Kind, Vector3 Feet, float Yaw, NpcAction Action, int Health, bool KnockedOut, bool HasProduct = false, ulong? House = null);

/// <summary>
/// An NPC that a server moves: it stands where the server says and only animates here. It has no behaviour of its own
/// and touches no blocks, so every player sees the same character do the same.
/// </summary>
public sealed class RemoteNpc : Entity
{
    private readonly VoiceTimer _voice = new(Random.Shared);
    private NpcState _state;

    public RemoteNpc(CharacterModel model, in NpcState state) : base(model, state.Feet, (_, _, _) => false, (_, _, _) => false)
    {
        _state = state;
        Yaw = state.Yaw;
        Lying = state.KnockedOut ? 1 : 0;
    }

    /// <summary>The server's id of it, which punches name.</summary>
    public int ServerId => _state.Id;
    /// <summary>The <see cref="Residence.Seed"/> of the house it lives in; null for others, and until the server has said so.</summary>
    public ulong? House => _state.House;
    /// <summary>Whether it is running away.</summary>
    public bool IsRunning => _state.Action == NpcAction.Run;
    /// <summary>Whether it has something to give, see <see cref="Npc.HasProduct"/>.</summary>
    public bool HasProduct => _state.HasProduct && _taken <= 0;

    /// <summary>Seconds after taking it until the server's word counts again: older news of it may still be on the way.</summary>
    private const float TakenSeconds = 2;
    private float _taken;

    /// <summary>Takes what it has to give, ahead of the server's news.</summary>
    public bool TakeProduct()
    {
        if (!HasProduct) return false;
        _taken = TakenSeconds;
        return true;
    }

    public override int Health => _state.Health;
    public override bool KnockedOut => _state.KnockedOut;

    /// <summary>Where it is on the next tick.</summary>
    public void Follow(in NpcState state) => _state = state;

    /// <summary>Flashes red: the server counted a hit on it.</summary>
    public void Hurt() => HurtFlash = 1;

    public override bool TakeVoiceCue(float seconds, Vector3 listener) => _state.Action != NpcAction.Sleep && _voice.Take(seconds, Body.Position, listener);

    protected override void Simulate(float seconds)
    {
        _taken = Math.Max(0, _taken - seconds);
        HurtFlash = Math.Max(0, HurtFlash - seconds * 3);
        Lying = KnockedOut ? Math.Min(1, Lying + seconds * 4) : Math.Max(0, Lying - seconds * 3);
        var moved = _state.Feet - Body.Position;
        Body.Position = _state.Feet;
        Yaw = _state.Yaw;
        float speed = seconds > 0 ? new Vector2(moved.X, moved.Z).Length() / seconds : 0;
        Npc.Play(Animator, _state.Action);
        Animator.Update(seconds, MathF.Min(speed, Animator.Model.WalkSpeed * Npc.FleeSpeedFactor));
    }
}
