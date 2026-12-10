using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// A non-player character with retro-game behaviour: stand around, pick a direction, stroll for a few seconds,
/// hop over what blocks the way, turn back at water and stay near home. Physics is the player's
/// <see cref="PlayerBody"/>, so NPCs climb one-block ledges, fall and swim like the player.
/// </summary>
public sealed class Npc
{
    /// <summary>How far an NPC strolls from where it appeared before it heads back.</summary>
    public const float HomeRadius = 10f;
    /// <summary>Turning speed in radians per second.</summary>
    public const float TurnRate = 5f;
    public const float MinIdleSeconds = 1.5f, MaxIdleSeconds = 5f;
    public const float MinWalkSeconds = 1.5f, MaxWalkSeconds = 4.5f;
    /// <summary>Gap between an NPC's calls (cackle, giggle, ...) and how close the player must be to hear one.</summary>
    public const float MinVoiceSeconds = 8f, MaxVoiceSeconds = 25f, VoiceDistance = 20f;

    private readonly Random _random;
    private readonly Func<int, int, int, bool> _isFluid;
    private float _stateLeft;
    private float _heading;
    private float _airSeconds;
    private float _blockedSeconds;
    private float _voiceLeft;

    public PlayerBody Body { get; }
    /// <summary>Feet position before the last <see cref="Update"/>, for drawing between two simulation ticks.</summary>
    public Vector3 PreviousPosition { get; private set; }

    /// <summary>Where to draw the feet <paramref name="alpha"/> (0..1) of the way from the last tick to the next.</summary>
    public Vector3 DrawPosition(float alpha)
    {
        var current = Body.Position;
        // A jump of several blocks (a wrap across the world seam) is drawn where the NPC is now.
        if (Vector3.DistanceSquared(PreviousPosition, current) > 4) return current;
        return Vector3.Lerp(PreviousPosition, current, Math.Clamp(alpha, 0, 1));
    }
    public CharacterAnimator Animator { get; }
    public Vector3 Home { get; }
    /// <summary>Facing in radians; 0 faces +Z.</summary>
    public float Yaw { get; private set; }
    public bool Walking { get; private set; }
    /// <summary>Horizontal speed reached in the last update, in blocks per second.</summary>
    public float Speed { get; private set; }

    public Npc(CharacterModel model, Vector3 feet, Func<int, int, int, bool> isSolid, Func<int, int, int, bool> isFluid, Random random)
    {
        _random = random;
        _isFluid = isFluid;
        Body = new PlayerBody(feet, isSolid, isFluid);
        PreviousPosition = feet;
        Animator = new CharacterAnimator(model);
        Animator.Play("idle");
        Home = feet;
        Yaw = _heading = (float)(random.NextDouble() * MathF.Tau);
        _stateLeft = Between(MinIdleSeconds, MaxIdleSeconds);
        _voiceLeft = Between(2f, MaxVoiceSeconds);
    }

    /// <summary>
    /// True about every <see cref="MinVoiceSeconds"/> to <see cref="MaxVoiceSeconds"/> seconds while
    /// <paramref name="listener"/> is within <see cref="VoiceDistance"/>; the caller then plays the NPC's sound.
    /// </summary>
    public bool TakeVoiceCue(float seconds, Vector3 listener)
    {
        _voiceLeft -= seconds;
        if (_voiceLeft > 0) return false;
        _voiceLeft = Between(MinVoiceSeconds, MaxVoiceSeconds);
        return Vector3.Distance(listener, Body.Position) < VoiceDistance;
    }

    public void Update(float seconds)
    {
        PreviousPosition = Body.Position;
        _stateLeft -= seconds;
        if (_stateLeft <= 0)
        {
            Walking = !Walking;
            _stateLeft = Walking ? Between(MinWalkSeconds, MaxWalkSeconds) : Between(MinIdleSeconds, MaxIdleSeconds);
            if (Walking) _heading = PickHeading();
        }

        Yaw = AngleDifference(0, TurnToward(Yaw, _heading, TurnRate * seconds));
        var forward = new Vector2(MathF.Sin(Yaw), MathF.Cos(Yaw));
        bool jump = false;
        if (Walking)
        {
            var feet = Body.Position;
            var ahead = feet + new Vector3(forward.X, 0, forward.Y) * 0.8f;
            // Stay on land: turn around before stepping into water (unless already swimming).
            bool facingHeading = MathF.Abs(AngleDifference(Yaw, _heading)) < 1.2f;
            if (facingHeading && !Body.InFluid && (_isFluid(Floor(ahead.X), Floor(feet.Y), Floor(ahead.Z)) || _isFluid(Floor(ahead.X), Floor(feet.Y) - 1, Floor(ahead.Z))))
                _heading = AngleDifference(0, Yaw + MathF.PI);
            jump = Body.InFluid || _blockedSeconds > 0.3f;
        }

        var before = Body.Position;
        float speed = Walking && MathF.Abs(AngleDifference(Yaw, _heading)) < 1.2f ? Animator.Model.WalkSpeed : 0;
        Body.Step(seconds, forward * speed, jump);
        var moved = Body.Position - before;
        Speed = seconds > 0 ? new Vector2(moved.X, moved.Z).Length() / seconds : 0;

        // Walls that the step-up cannot climb: hop, and give up on this direction if that fails too.
        if (speed > 0 && Speed < speed * 0.3f) _blockedSeconds += seconds;
        else _blockedSeconds = 0;
        if (_blockedSeconds > 1f) { _heading = PickHeading(); _blockedSeconds = 0; }

        _airSeconds = Body.OnGround || Body.InFluid ? 0 : _airSeconds + seconds;
        if (Body.InFluid) Animator.Play("swim", "walk", "idle");
        else if (_airSeconds > 0.15f) Animator.Play("fall", "jump", "idle");
        else if (Speed > 0.3f) Animator.Play("walk", "idle");
        else Animator.Play("idle");
        Animator.Update(seconds, Speed);
    }

    /// <summary>Random heading; beyond <see cref="HomeRadius"/> it points roughly back home.</summary>
    private float PickHeading()
    {
        var toHome = Home - Body.Position;
        float wander = (float)(_random.NextDouble() * MathF.Tau);
        if (new Vector2(toHome.X, toHome.Z).Length() > HomeRadius)
            return CharacterAnimator.YawOf(toHome.X, toHome.Z) + (float)(_random.NextDouble() - 0.5);
        return wander;
    }

    private float Between(float min, float max) => min + (float)_random.NextDouble() * (max - min);

    private static int Floor(float v) => (int)MathF.Floor(v);

    /// <summary>Signed smallest angle from <paramref name="from"/> to <paramref name="to"/>, in (-pi, pi].</summary>
    public static float AngleDifference(float from, float to)
    {
        float d = (to - from) % MathF.Tau;
        if (d > MathF.PI) d -= MathF.Tau;
        if (d <= -MathF.PI) d += MathF.Tau;
        return d;
    }

    /// <summary>Turns <paramref name="from"/> toward <paramref name="to"/> by at most <paramref name="maxStep"/> radians.</summary>
    public static float TurnToward(float from, float to, float maxStep)
    {
        float d = AngleDifference(from, to);
        return from + Math.Clamp(d, -maxStep, maxStep);
    }
}
