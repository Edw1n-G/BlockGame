namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>Gradient noise that repeats exactly once around the planet, so there is no seam to blend. The same numbers for the same seed.</summary>
public static class PlanetNoise
{
    /// <summary>A number in 0..1 that belongs to two integers and a seed.</summary>
    public static float Random(int x, int z, int seed) => (Hash(x, z, seed) >> 8) / 16777216f;

    private static uint Hash(int x, int z, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            h *= 2246822519;
            return h ^ (h >> 13);
        }
    }

    /// <summary>Several layers of noise, each twice as fine as the one before; about -1..1.</summary>
    /// <param name="u">The place around the planet, 0..1. <paramref name="v"/> likewise from north to south.</param>
    /// <param name="cells">How often the coarsest layer changes around the planet.</param>
    /// <param name="gain">How strong each layer is beside the one before.</param>
    public static float Fractal(float u, float v, int cells, int layers, int seed, float gain = 0.5f)
    {
        float sum = 0, strength = 1, total = 0;
        for (int layer = 0; layer < layers; layer++, strength *= gain, cells *= 2)
        {
            sum += strength * Single(u * cells, v * cells, cells, seed + layer * 17);
            total += strength;
        }
        return sum / total;
    }

    private static float Single(float x, float z, int period, int seed)
    {
        int left = (int)MathF.Floor(x), top = (int)MathF.Floor(z);
        float fx = x - left, fz = z - top;
        int x0 = Wrap(left, period), x1 = Wrap(left + 1, period), z0 = Wrap(top, period), z1 = Wrap(top + 1, period);
        float a = Slope(x0, z0, seed, fx, fz), b = Slope(x1, z0, seed, fx - 1, fz);
        float c = Slope(x0, z1, seed, fx, fz - 1), d = Slope(x1, z1, seed, fx - 1, fz - 1);
        float u = Ease(fx), v = Ease(fz);
        float upper = a + (b - a) * u, lower = c + (d - c) * u;
        return 1.5f * (upper + (lower - upper) * v);
    }

    private static float Slope(int x, int z, int seed, float dx, float dz)
    {
        var (sin, cos) = MathF.SinCos(Random(x, z, seed) * MathF.Tau);
        return cos * dx + sin * dz;
    }

    private static float Ease(float t) => t * t * t * (t * (t * 6 - 15) + 10);

    private static int Wrap(int value, int period)
    {
        value %= period;
        return value < 0 ? value + period : value;
    }
}
