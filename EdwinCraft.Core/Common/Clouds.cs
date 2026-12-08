using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Cloud parameters for the sky shader. Clouds are a 2D noise layer on a plane above the camera,
/// drifting with the wind; rain makes the sky more overcast.
/// </summary>
public static class Clouds
{
    /// <summary>Share of the sky covered in clear weather.</summary>
    public const float ClearCover = 0.4f;
    /// <summary>Share of the sky covered during full rain.</summary>
    public const float RainCover = 0.85f;
    /// <summary>Drift in cloud-plane units per second (one unit is roughly one cloud).</summary>
    public static readonly Vector2 Wind = new(0.004f, 0.0015f);

    /// <summary>Cloud cover in [0, 1] for a rain intensity in [0, 1].</summary>
    public static float Cover(float rainIntensity) =>
        ClearCover + (RainCover - ClearCover) * Math.Clamp(rainIntensity, 0, 1);

    /// <summary>Noise offset after the given seconds; wraps so float precision stays fine in long sessions.</summary>
    public static Vector2 Offset(double seconds)
    {
        const double period = 1000.0;
        return new Vector2((float)(seconds * Wind.X % period), (float)(seconds * Wind.Y % period));
    }
}
