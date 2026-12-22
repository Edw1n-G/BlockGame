using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Sky color and light level over a day. Time of day is a fraction in [0, 1):
/// 0 is midnight, 0.25 sunrise, 0.5 noon and 0.75 sunset.
/// </summary>
public static class DayCycle
{
    /// <summary>Daytime sky (cornflower blue, the original clear color).</summary>
    public static readonly Vector3 DaySky = new(100f / 255f, 149f / 255f, 237f / 255f);
    public static readonly Vector3 NightSky = new(0.02f, 0.03f, 0.08f);
    public static readonly Vector3 SunsetSky = new(0.95f, 0.55f, 0.3f);
    /// <summary>Terrain light multiplier at midnight; 1 at day.</summary>
    public const float NightLight = 0.25f;
    /// <summary>Time of day when a world starts (mid-morning).</summary>
    public const float StartTime = 0.32f;

    /// <summary>Sun height: -1 at midnight, 0 at sunrise and sunset, 1 at noon.</summary>
    public static float SunHeight(float time) => -MathF.Cos(Wrap(time) * MathF.Tau);

    /// <summary>Terrain light multiplier, from <see cref="NightLight"/> to 1.</summary>
    public static float Light(float time) => NightLight + (1 - NightLight) * Day(time);

    /// <summary>
    /// How much it is night for night life (crickets, fireflies): 0 above about 60 % daylight, rising to 1 at full
    /// night (<see cref="NightLight"/>). Takes the <see cref="Light"/> value.
    /// </summary>
    public static float Nightness(float daylight) => Math.Clamp((0.6f - daylight) / (0.6f - NightLight), 0f, 1f);

    /// <summary>Sky and fog color, with a warm tint around sunrise and sunset.</summary>
    public static Vector3 SkyColor(float time)
    {
        float sun = SunHeight(time);
        Vector3 sky = Vector3.Lerp(NightSky, DaySky, Day(time));
        float glow = 0.6f * MathF.Exp(-(sun / 0.15f) * (sun / 0.15f));
        return Vector3.Lerp(sky, SunsetSky, glow);
    }

    public static readonly Vector3 DayZenith = new(0.18f, 0.36f, 0.82f);
    public static readonly Vector3 NightZenith = new(0.005f, 0.01f, 0.03f);

    /// <summary>0 by day, 1 at night; fades in stars and the moon.</summary>
    public static float Night(float time) => 1 - Day(time);

    /// <summary>Sky color straight up; the horizon uses <see cref="SkyColor"/>.</summary>
    public static Vector3 ZenithColor(float time) => Vector3.Lerp(NightZenith, DayZenith, Day(time));

    /// <summary>Unit direction toward the sun: rises in +X, overhead at noon, sets in -X, tilted toward +Z.</summary>
    public static Vector3 SunDirection(float time)
    {
        float angle = Wrap(time) * MathF.Tau;
        return Vector3.Normalize(new Vector3(MathF.Sin(angle), -MathF.Cos(angle), 0.25f));
    }

    /// <summary>How far the sky has turned since midnight, in radians; the stars turn with the sun and the moon.</summary>
    public static float SkyAngle(float time) => Wrap(time) * MathF.Tau;

    /// <summary>Days from one full moon to the next.</summary>
    public const int MoonDays = 8;

    /// <summary>
    /// Phase of the moon in [0, 1): 0 is new, 0.5 full. Takes the seconds a world has run (<see cref="WorldClock.WeatherSeconds"/>,
    /// which never jumps back); a new world starts at full moon, so its first night is a bright one.
    /// </summary>
    public static float MoonPhase(double worldSeconds, float dayLengthSeconds)
    {
        if (dayLengthSeconds <= 0) return 0.5f;
        double phase = worldSeconds / (dayLengthSeconds * (double)MoonDays) + 0.5;
        return (float)(phase - Math.Floor(phase));
    }

    /// <summary>Advances the time of day by <paramref name="seconds"/> for a day of <paramref name="dayLengthSeconds"/>.</summary>
    public static float Advance(float time, double seconds, float dayLengthSeconds) =>
        dayLengthSeconds <= 0 ? Wrap(time) : Wrap(time + (float)(seconds / dayLengthSeconds));

    /// <summary>Time of day as a 24-hour clock string, e.g. 12:00 at noon.</summary>
    public static string Clock(float time)
    {
        int minutes = (int)(Wrap(time) * 24 * 60) % (24 * 60);
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    private static float Day(float time)
    {
        float x = Math.Clamp((SunHeight(time) + 0.15f) / 0.4f, 0, 1);
        return x * x * (3 - 2 * x);
    }

    private static float Wrap(float time) => time - MathF.Floor(time);
}
