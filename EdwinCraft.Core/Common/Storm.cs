using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>One lightning bolt: where it comes down around the viewer and when, on the weather clock.</summary>
public readonly record struct LightningStrike(long Slot, double Time, float Angle, float Distance)
{
    /// <summary>Horizontal direction from the viewer.</summary>
    public Vector3 Direction => new(MathF.Sin(Angle), 0, MathF.Cos(Angle));
    /// <summary>When its thunder arrives, on the weather clock.</summary>
    public double ThunderTime => Time + Distance / Storm.SoundSpeed;
}

/// <summary>
/// Thunderstorms: every other shower of <see cref="Rain"/> has lightning while it rains hard. Everything follows from
/// the weather clock, so all players of a world see the flashes at the same time. Pure logic.
/// </summary>
public static class Storm
{
    /// <summary>One strike falls somewhere in each slot. Longer than two flashes, so the light never flickers fast.</summary>
    public const double SlotSeconds = 11;
    /// <summary>Rain from this strength on brings lightning.</summary>
    public const float MinRain = 0.7f;
    public const float MinDistance = 90, MaxDistance = 420;
    /// <summary>Blocks per second. Half the real speed, so thunder trails the flash audibly at these distances.</summary>
    public const float SoundSpeed = 170;
    /// <summary>Seconds the sky stays lit, and seconds the bolt itself shows.</summary>
    public const float FlashSeconds = 0.6f, BoltSeconds = 0.3f;
    private const float RiseSeconds = 0.04f;

    /// <summary>Whether the shower of this moment is a thunderstorm.</summary>
    public static bool IsStorm(double weatherSeconds) => (long)Math.Floor(weatherSeconds / Rain.CycleSeconds) % 2 == 0;

    /// <summary>The newest strike up to now; null when the weather had none in this slot or the one before.</summary>
    public static LightningStrike? Latest(double weatherSeconds)
    {
        long slot = (long)Math.Floor(weatherSeconds / SlotSeconds);
        return StrikeIn(slot) is { } now && now.Time <= weatherSeconds ? now : StrikeIn(slot - 1);
    }

    /// <summary>The strike of one slot of the weather clock, or null when there is no storm then.</summary>
    public static LightningStrike? StrikeIn(long slot)
    {
        if (slot < 0) return null;
        double time = TimeIn(slot);
        if (!IsStorm(time) || Rain.Intensity(time) < MinRain) return null;
        return new(slot, time, Hash(slot, 2) * MathF.Tau, MinDistance + (MaxDistance - MinDistance) * Hash(slot, 3));
    }

    /// <summary>When in its slot a strike falls: between 10 and 80 %, so two are at least 3 seconds apart.</summary>
    internal static double TimeIn(long slot) => (slot + 0.1 + 0.7 * Hash(slot, 1)) * SlotSeconds;

    /// <summary>Light of a strike in [0, 1], <paramref name="age"/> seconds after it: up at once, then fading.</summary>
    public static float Flash(double age)
    {
        if (age < 0 || age >= FlashSeconds) return 0;
        if (age < RiseSeconds) return (float)age / RiseSeconds;
        float left = 1 - (float)(age - RiseSeconds) / (FlashSeconds - RiseSeconds);
        return left * left;
    }

    /// <summary>
    /// Fills <paramref name="points"/> with a jagged path from <paramref name="top"/> to <paramref name="bottom"/>; the
    /// same <paramref name="seed"/> gives the same bolt.
    /// </summary>
    public static void Bolt(Vector3 top, Vector3 bottom, long seed, Span<Vector3> points)
    {
        float spread = Vector3.Distance(top, bottom) * 0.03f;
        for (int i = 0; i < points.Length; i++)
        {
            float t = i / (float)(points.Length - 1);
            // Straight at both ends.
            float reach = i == 0 || i == points.Length - 1 ? 0 : spread;
            points[i] = Vector3.Lerp(top, bottom, t)
                + new Vector3(Hash(seed, 10 + 2 * i) * 2 - 1, 0, Hash(seed, 11 + 2 * i) * 2 - 1) * reach;
        }
    }

    // Even noise in [0, 1) from a slot and a purpose (SplitMix64).
    private static float Hash(long value, int purpose)
    {
        ulong z = (ulong)value * 0x9E3779B97F4A7C15 + (ulong)purpose * 0xD1B54A32D192ED03 + 0x632BE59BD9B4E019;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return ((z ^ (z >> 31)) >> 40) / (float)(1 << 24);
    }
}
