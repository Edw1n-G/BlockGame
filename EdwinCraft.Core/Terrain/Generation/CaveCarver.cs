using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>
/// Spaghetti caves: a block is carved where two independent smooth 3D noise fields are both
/// close to their middle value, which traces long winding tunnels. The fields are sampled on a
/// 4-block grid and interpolated, so carving costs little next to terrain generation. Results
/// are a pure function of seed and world position, so chunks agree at their borders.
/// </summary>
public static class CaveCarver
{
    /// <summary>Tunnel width threshold: larger values give wider, more frequent caves.</summary>
    public const float Width = 0.07f;
    /// <summary>World blocks per noise cell.</summary>
    public const float Scale = 28f;
    /// <summary>Caves only form below this world Y, keeping mountain tops intact.</summary>
    public const int MaxY = 48;
    private const int Grid = 4;

    /// <summary>
    /// Fills <paramref name="carve"/> (16³, x*256 + y*16 + z) with whether each block is inside a tunnel.
    /// Returns false (and leaves the mask untouched) when the chunk lies entirely above <see cref="MaxY"/>.
    /// With <paramref name="border"/> the mask is 18³ and includes the neighbors' nearest cells, each as its own chunk
    /// computes it (the noise grid stays aligned to the chunk).
    /// </summary>
    public static bool Fill(Span<bool> carve, int seed, int chunkStartX, int chunkStartY, int chunkStartZ, int stepSize, bool border = false)
    {
        int size = border ? 18 : 16, gridPoints = border ? 16 / Grid + 3 : 16 / Grid + 1, first = border ? Grid - 1 : 0;
        if (chunkStartY - (border ? stepSize : 0) >= MaxY) return false;
        if (border) { chunkStartX -= Grid * stepSize; chunkStartY -= Grid * stepSize; chunkStartZ -= Grid * stepSize; }
        Span<float> a = stackalloc float[gridPoints * gridPoints * gridPoints];
        Span<float> b = stackalloc float[gridPoints * gridPoints * gridPoints];
        for (int gx = 0; gx < gridPoints; gx++)
        for (int gy = 0; gy < gridPoints; gy++)
        for (int gz = 0; gz < gridPoints; gz++)
        {
            int px = chunkStartX + gx * Grid * stepSize;
            float wy = (chunkStartY + gy * Grid * stepSize) / Scale;
            int pz = chunkStartZ + gz * Grid * stepSize;
            int i = (gx * gridPoints + gy) * gridPoints + gz;
            a[i] = Blended(seed, px, wy, pz, false);
            b[i] = Blended(seed, px, wy, pz, true);
        }

        // A grid cell can hold a tunnel only if both fields reach the middle band somewhere between its corners
        // (interpolation stays within the corner values); most cells don't, and skip the per-block interpolation.
        int cellsPerAxis = gridPoints - 1;
        Span<bool> maybe = stackalloc bool[cellsPerAxis * cellsPerAxis * cellsPerAxis];
        for (int gx = 0; gx < cellsPerAxis; gx++)
        for (int gy = 0; gy < cellsPerAxis; gy++)
        for (int gz = 0; gz < cellsPerAxis; gz++)
            maybe[(gx * cellsPerAxis + gy) * cellsPerAxis + gz] =
                ReachesBand(a, gridPoints, gx, gy, gz) && ReachesBand(b, gridPoints, gx, gy, gz);

        for (int x = 0; x < size; x++)
        for (int y = 0; y < size; y++)
        {
            bool tooHigh = chunkStartY + (first + y) * stepSize >= MaxY;
            for (int z = 0; z < size; z++)
            {
                int index = (x * size + y) * size + z;
                if (tooHigh || !maybe[(((first + x) / Grid * cellsPerAxis) + (first + y) / Grid) * cellsPerAxis + (first + z) / Grid])
                {
                    carve[index] = false;
                    continue;
                }
                float na = Interpolate(a, gridPoints, first + x, first + y, first + z), nb = Interpolate(b, gridPoints, first + x, first + y, first + z);
                carve[index] = MathF.Abs(na - 0.5f) < Width && MathF.Abs(nb - 0.5f) < Width;
            }
        }
        return true;
    }

    // A small margin keeps rounding in the interpolation from carving a block this test ruled out.
    private static bool ReachesBand(ReadOnlySpan<float> grid, int gridPoints, int gx, int gy, int gz)
    {
        float min = float.MaxValue, max = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            float value = grid[((gx + (i >> 2)) * gridPoints + gy + ((i >> 1) & 1)) * gridPoints + gz + (i & 1)];
            min = MathF.Min(min, value);
            max = MathF.Max(max, value);
        }
        return max > 0.5f - Width - 1e-4f && min < 0.5f + Width + 1e-4f;
    }

    // On a wrap-around world the fields blend into the other side before the +X/+Z border,
    // like the terrain density (see TerrainGenerator.FillDensity), so tunnels cross the border.
    private static float Blended(int seed, int x, float wy, int z, bool second)
    {
        float wx = WorldWrap.BlendWeight(x), wz = WorldWrap.BlendWeight(z);
        if (wx == 0 && wz == 0) return Field(seed, x, wy, z, second);
        int period = WorldWrap.PeriodBlocks;
        float value = (1 - wx) * (1 - wz) * Field(seed, x, wy, z, second);
        if (wx != 0) value += wx * (1 - wz) * Field(seed, x - period, wy, z, second);
        if (wz != 0) value += (1 - wx) * wz * Field(seed, x, wy, z - period, second);
        if (wx != 0 && wz != 0) value += wx * wz * Field(seed, x - period, wy, z - period, second);
        return value;
    }

    private static float Field(int seed, int x, float wy, int z, bool second)
    {
        float wx = x / Scale, wz = z / Scale;
        return second
            ? ValueNoise(seed ^ 0x5bd1e995, wx + 17.3f, wy * 1.6f, wz - 9.1f)
            : ValueNoise(seed, wx, wy * 1.6f, wz);
    }

    private static float Interpolate(ReadOnlySpan<float> grid, int gridPoints, int x, int y, int z)
    {
        int gx = x / Grid, gy = y / Grid, gz = z / Grid;
        float fx = (x % Grid) / (float)Grid, fy = (y % Grid) / (float)Grid, fz = (z % Grid) / (float)Grid;
        int i000 = (gx * gridPoints + gy) * gridPoints + gz;
        int dX = gridPoints * gridPoints, dY = gridPoints;
        const int dZ = 1;
        float x00 = Lerp(grid[i000], grid[i000 + dX], fx), x10 = Lerp(grid[i000 + dY], grid[i000 + dX + dY], fx);
        float x01 = Lerp(grid[i000 + dZ], grid[i000 + dX + dZ], fx), x11 = Lerp(grid[i000 + dY + dZ], grid[i000 + dX + dY + dZ], fx);
        return Lerp(Lerp(x00, x10, fy), Lerp(x01, x11, fy), fz);
    }

    /// <summary>Smooth value noise in [0, 1].</summary>
    internal static float ValueNoise(int seed, float x, float y, float z)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
        float fx = Smooth(x - ix), fy = Smooth(y - iy), fz = Smooth(z - iz);
        float c000 = Hash(seed, ix, iy, iz), c100 = Hash(seed, ix + 1, iy, iz);
        float c010 = Hash(seed, ix, iy + 1, iz), c110 = Hash(seed, ix + 1, iy + 1, iz);
        float c001 = Hash(seed, ix, iy, iz + 1), c101 = Hash(seed, ix + 1, iy, iz + 1);
        float c011 = Hash(seed, ix, iy + 1, iz + 1), c111 = Hash(seed, ix + 1, iy + 1, iz + 1);
        return Lerp(Lerp(Lerp(c000, c100, fx), Lerp(c010, c110, fx), fy),
                    Lerp(Lerp(c001, c101, fx), Lerp(c011, c111, fx), fy), fz);
    }

    private static float Hash(int seed, int x, int y, int z)
    {
        ulong h = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL;
        h ^= (ulong)(uint)x * 0xBF58476D1CE4E5B9UL;
        h ^= (ulong)(uint)y * 0x94D049BB133111EBUL;
        h ^= (ulong)(uint)z * 0xD6E8FEB86659FD93UL;
        h ^= h >> 31; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 29;
        return (h >> 40) / (float)(1 << 24);
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);
    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
