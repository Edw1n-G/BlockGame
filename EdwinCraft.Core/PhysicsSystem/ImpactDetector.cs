namespace EdwinCraft.Core.PhysicsSystem;

public enum Impact { None, Landing, Splash }

/// <summary>
/// Tells when a falling body hits the ground or a fluid, and how hard. It compares two looks at the body, because the body
/// itself has already stopped when it reports the ground.
/// </summary>
public sealed class ImpactDetector
{
    /// <summary>Slowest fall that counts, in blocks per second. A plain jump lands at 8.4 and raises no dust.</summary>
    public const float LandingSpeed = 10f, SplashSpeed = 3f;
    /// <summary>Speed of the hardest impact.</summary>
    public const float FullSpeed = 25f;

    private bool _known, _onGround, _inFluid;
    private float _fallSpeed;

    /// <summary>Compares the body with the last call. <paramref name="strength"/> is 0 (softest that counts) to 1.</summary>
    /// <param name="body">Null while there is none (flying); the first look at a body never is an impact.</param>
    public Impact Update(PlayerBody? body, out float strength)
    {
        strength = 0;
        if (body == null) { _known = false; return Impact.None; }
        bool onGround = body.OnGround, inFluid = body.InFluid;
        var impact = !_known ? Impact.None
            : inFluid && !_inFluid && _fallSpeed >= SplashSpeed ? Impact.Splash
            : onGround && !_onGround && !inFluid && _fallSpeed >= LandingSpeed ? Impact.Landing
            : Impact.None;
        if (impact != Impact.None)
        {
            float slowest = impact == Impact.Splash ? SplashSpeed : LandingSpeed;
            strength = Math.Clamp((_fallSpeed - slowest) / (FullSpeed - slowest), 0, 1);
        }
        (_known, _onGround, _inFluid, _fallSpeed) = (true, onGround, inFluid, -body.VerticalVelocity);
        return impact;
    }
}
