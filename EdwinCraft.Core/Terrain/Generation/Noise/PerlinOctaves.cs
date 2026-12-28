using System.Numerics;
using System.Runtime.Intrinsics;
using static EdwinCraft.Core.Terrain.Generation.Noise.NoiseMath;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>FastNoise2's "Fractal FBm" over "Perlin".</summary>
internal sealed class PerlinOctaves(float featureScale, int seedOffset, float min, float max, int octaves, float lacunarity, float gain, float weightedStrength)
{
    private const double Bounding = 1.0363423824310302734375;
    private readonly float _frequency = 1f / featureScale;
    private readonly OutputRange _range = new(min, max, (float)-Bounding, (float)Bounding);

    /// <summary>The least and the most the sum can be.</summary>
    public (float Low, float High) Bounds { get; } = BoundsOf(min, max, octaves, gain, weightedStrength);

    private static (float, float) BoundsOf(float min, float max, int octaves, float gain, float weightedStrength)
    {
        // What the later octaves add grows evenly with the loudness, which changes evenly with this octave: the ends are extremes.
        float low = 0, high = 0;
        for (int octave = 0; octave < octaves; octave++)
        {
            float atMin = gain * (1 + ((min + 1) * 0.5f - 1) * weightedStrength), atMax = gain * (1 + ((max + 1) * 0.5f - 1) * weightedStrength);
            ReadOnlySpan<float> ends = [min + low * atMin, min + high * atMin, max + low * atMax, max + high * atMax];
            (low, high) = (float.MaxValue, float.MinValue);
            foreach (float end in ends) (low, high) = (MathF.Min(low, end), MathF.Max(high, end));
        }
        return (low, high);
    }

    // How loud the next octave is: less where this one is low.
    private Vector256<float> Next(Vector256<float> loudness, Vector256<float> noise) =>
        loudness * Lerp(Vector256<float>.One, (noise + Vector256<float>.One) * Vector256.Create(0.5f), Vector256.Create(weightedStrength)) * Vector256.Create(gain);

    /// <summary>The noise at eight positions.</summary>
    public Vector256<float> At(Vector256<float> x, Vector256<float> y, Vector256<float> z, int seed)
    {
        seed += seedOffset;
        var (sum, loudness, scale) = (Vector256<float>.Zero, Vector256<float>.One, _frequency);
        for (int octave = 0; octave < octaves; octave++, seed++, scale *= lacunarity)
        {
            var f = Vector256.Create(scale);
            var noise = _range.Of(Perlin(x * f, y * f, z * f, Vector256.Create(seed)));
            sum = Vector256.FusedMultiplyAdd(noise, loudness, sum);
            loudness = Next(loudness, noise);
        }
        return sum;
    }

    private static Vector256<float> Perlin(Vector256<float> x, Vector256<float> y, Vector256<float> z, Vector256<int> seed)
    {
        Vector256<float> xc = Vector256.Floor(x), yc = Vector256.Floor(y), zc = Vector256.Floor(z);
        Vector256<int> x0 = Vector256.ConvertToInt32(xc) * Vector256.Create(PrimeX), y0 = Vector256.ConvertToInt32(yc) * Vector256.Create(PrimeY),
            z0 = Vector256.ConvertToInt32(zc) * Vector256.Create(PrimeZ);
        Vector256<int> x1 = x0 + Vector256.Create(PrimeX), y1 = y0 + Vector256.Create(PrimeY), z1 = z0 + Vector256.Create(PrimeZ) ^ seed;
        z0 ^= seed;
        var one = Vector256<float>.One;
        Vector256<float> fx = x - xc, fy = y - yc, fz = z - zc, gx = fx - one, gy = fy - one, gz = fz - one;
        Vector256<float> wx = Quintic(fx), wy = Quintic(fy), wz = Quintic(fz);
        return Lerp(
            Lerp(Pair(y0 ^ z0, fy, fz), Pair(y1 ^ z0, gy, fz), wy),
            Lerp(Pair(y0 ^ z1, fy, gz), Pair(y1 ^ z1, gy, gz), wy), wz);

        Vector256<float> Pair(Vector256<int> yz, Vector256<float> toY, Vector256<float> toZ) =>
            Lerp(GradientDot(GradientHash(x0 ^ yz), fx, toY, toZ), GradientDot(GradientHash(x1 ^ yz), gx, toY, toZ), wx);
    }
}
