using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Core.Entities;

/// <summary>
/// Something that moves around the world with a body and a character model: an <see cref="Npc"/>, or a
/// <see cref="RemoteNpc"/> that a server moves. Simulated on the tick by <see cref="EntityWorld"/>, drawn from <see cref="Snapshot"/> between two ticks.
/// Deliberately small: no component system, just the state every moving character shares.
/// </summary>
public abstract class Entity
{
    protected Entity(CharacterModel model, Vector3 feet, Func<int, int, int, bool> isSolid, Func<int, int, int, bool> isFluid,
        Func<int, int, int, BlockShape>? shapeAt = null)
    {
        Body = new PlayerBody(feet, isSolid, isFluid, model.Body.Width / 2, model.Body.Height, shapeAt);
        PreviousPosition = feet;
        Animator = new CharacterAnimator(model);
        Animator.Play("idle");
    }

    /// <summary>Unique within its <see cref="EntityWorld"/>; 0 until added. Ids are not reused.</summary>
    public int Id { get; internal set; }
    /// <summary>What it is, for saving and replication: the character model's name (e.g. "witch").</summary>
    public string Kind => Animator.Model.Name;
    /// <summary>Physics body (the player's rules: step-up, gravity, swimming; the size is the model's).</summary>
    public PlayerBody Body { get; }
    public CharacterAnimator Animator { get; }
    /// <summary>Facing in radians; 0 faces +Z.</summary>
    public float Yaw { get; protected set; }
    /// <summary>Feet position before the last tick, for drawing between two ticks.</summary>
    public Vector3 PreviousPosition { get; private set; }

    /// <summary>Advances the entity by one simulation step.</summary>
    public void Tick(float seconds)
    {
        PreviousPosition = Body.Position;
        Simulate(seconds);
    }

    /// <summary>The entity's own behaviour for one step: move the body, turn, pick the animation.</summary>
    protected abstract void Simulate(float seconds);

    /// <summary>Where to draw the feet <paramref name="alpha"/> (0..1) of the way from the last tick to the next.</summary>
    public Vector3 DrawPosition(float alpha)
    {
        var current = Body.Position;
        // A jump of several blocks (a wrap across the world seam, a teleport) is drawn where the entity is now.
        if (Vector3.DistanceSquared(PreviousPosition, current) > 4) return current;
        return Vector3.Lerp(PreviousPosition, current, Math.Clamp(alpha, 0, 1));
    }

    /// <summary>What a renderer (or a network snapshot) needs to show the entity <paramref name="alpha"/> of the way to the next tick.</summary>
    public EntitySnapshot Snapshot(float alpha) => new(Id, Kind, Animator.Model, DrawPosition(alpha), Yaw, Animator.Pose, HurtFlash, Lying, Held);

    /// <summary>1 right after being hit, fading to 0: drawn as a red flash.</summary>
    public float HurtFlash { get; protected set; }
    /// <summary>0 standing .. 1 lying flat on the back (knocked out).</summary>
    public float Lying { get; protected set; }

    /// <summary>The block in its hand, 0 for none.</summary>
    public virtual ushort Held => 0;

    /// <summary>Hits left before it is knocked out.</summary>
    public virtual int Health => 0;
    /// <summary>Whether it lies on the ground; then it cannot be hit.</summary>
    public virtual bool KnockedOut => false;

    /// <summary>True now and then while <paramref name="listener"/> is near enough to hear it call; the caller then plays its sound.</summary>
    public virtual bool TakeVoiceCue(float seconds, Vector3 listener) => false;

    /// <summary>
    /// Hit by someone standing at <paramref name="attacker"/>: knocked back and up. Returns false when the entity
    /// cannot be hit now (already knocked out). Subclasses react (flee, fall over).
    /// </summary>
    public virtual bool Hit(Vector3 attacker, float damage) => false;
}

/// <summary>One entity as drawn this frame; <paramref name="Flash"/> and <paramref name="Lying"/> show hits.</summary>
public readonly record struct EntitySnapshot(int Id, string Kind, CharacterModel Model, Vector3 Feet, float Yaw, Matrix4x4[] Pose, float Flash = 0, float Lying = 0, ushort Held = 0);
