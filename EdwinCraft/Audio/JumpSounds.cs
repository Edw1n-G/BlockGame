using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Audio;

/// <summary>What a jump or a landing sounds like: how loud the feet and the thud of the body are, 0 for silent.</summary>
public readonly record struct JumpSound(float Feet, float Thud);

/// <summary>
/// Tells when a body pushes off the ground or comes down on it, and how loud that is. Like <see cref="ImpactDetector"/> it
/// compares two looks at the body, because a body that reports the ground has already stopped.
/// </summary>
public sealed class JumpSounds
{
    /// <summary>
    /// Slowest fall that is heard, in blocks per second. Walking down a slab lands at 5.3, down a whole block at 7.5 and a
    /// jump at 8.4; anything slower is the body settling on uneven ground.
    /// </summary>
    public const float QuietestFall = 4f;
    /// <summary>Loudness of the feet when jumping off.</summary>
    public const float PushOff = 0.22f;
    private const float QuietestFeet = 0.25f, LoudestFeet = 0.7f, QuietestThud = 0.25f, LoudestThud = 0.9f;

    private bool _known, _onGround;
    private float _velocity;

    /// <summary>Compares the body with the last call; null when there is nothing to hear.</summary>
    /// <param name="body">Null while there is none (flying); the first look at a body is silent.</param>
    public JumpSound? Update(PlayerBody? body)
    {
        if (body == null) { _known = false; return null; }
        bool onGround = body.OnGround, wasKnown = _known, wasOnGround = _onGround;
        float velocity = body.VerticalVelocity, before = _velocity;
        (_known, _onGround, _velocity) = (true, onGround, velocity);
        // Water breaks the fall and has its own splash.
        if (!wasKnown || body.InFluid) return null;

        bool rises = !onGround && velocity > 0;
        // With jump held down, the body can touch the ground and leave it again between two looks.
        if (!wasOnGround && -before >= QuietestFall && (onGround || rises)) return Landing(-before);
        return wasOnGround && rises ? new JumpSound(PushOff, 0) : null;
    }

    /// <summary>The feet get louder with the speed of the fall; the thud only joins in where a landing also raises dust.</summary>
    internal static JumpSound Landing(float speed) => new(
        Between(QuietestFeet, LoudestFeet, (speed - QuietestFall) / (ImpactDetector.FullSpeed - QuietestFall)),
        speed < ImpactDetector.LandingSpeed ? 0
            : Between(QuietestThud, LoudestThud, (speed - ImpactDetector.LandingSpeed) / (ImpactDetector.FullSpeed - ImpactDetector.LandingSpeed)));

    private static float Between(float from, float to, float share) => from + (to - from) * Math.Clamp(share, 0, 1);
}
