namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>Surface biomes: they change the top blocks and tree density, not the terrain shape (that stays the node tree's).</summary>
public enum Biome : byte
{
    /// <summary>The original look: grass, a tree in every 48 columns.</summary>
    Meadow,
    /// <summary>Grass with many trees.</summary>
    Forest,
    /// <summary>Open grass with few trees and more bushes.</summary>
    Plains,
    /// <summary>Sand on top and below, no plants.</summary>
    Desert,
    /// <summary>Snow on top at every height, a few trees.</summary>
    Snowy
}

/// <summary>
/// Picks a biome per block column from two smooth 2D noise fields (temperature and moisture) that vary over a few
/// hundred blocks. Pure and deterministic per seed and position, cheap enough to evaluate per column.
/// </summary>
public static class Biomes
{
    /// <summary>Blocks per noise cell: biome regions are roughly this size.</summary>
    public const float TemperatureScale = 384f, MoistureScale = 288f;

    public static Biome At(int seed, int x, int z)
    {
        float temperature = Fractal(seed, x / TemperatureScale, z / TemperatureScale);
        float moisture = Fractal(seed ^ 0x5bd1e995, x / MoistureScale, z / MoistureScale);
        return Classify(temperature, moisture);
    }

    /// <summary>Temperature and moisture in 0..1 to a biome. Thresholds give each biome a few tens of percent of the map.</summary>
    public static Biome Classify(float temperature, float moisture)
    {
        if (temperature < 0.36f) return Biome.Snowy;
        if (temperature > 0.6f && moisture < 0.47f) return Biome.Desert;
        if (moisture > 0.56f) return Biome.Forest;
        if (moisture < 0.44f) return Biome.Plains;
        return Biome.Meadow;
    }

    /// <summary>One column in this many tries to grow a tree; 0 means none.</summary>
    public static int TreeChance(Biome biome) => biome switch
    {
        Biome.Forest => 14,
        Biome.Plains => 200,
        Biome.Snowy => 90,
        Biome.Desert => 0,
        _ => TerrainGenerator.TreeChance
    };

    /// <summary>One column in this many tries to grow a bush; 0 means none.</summary>
    public static int BushChance(Biome biome) => biome switch
    {
        Biome.Plains => 18,
        Biome.Desert or Biome.Snowy => 0,
        _ => TerrainGenerator.BushChance
    };

    // Two octaves of value noise, 0..1.
    private static float Fractal(int seed, float x, float z) =>
        (ValueNoise(seed, x, z) * 2f + ValueNoise(seed + 101, x * 3.1f + 17.3f, z * 3.1f - 5.7f)) / 3f;

    private static float ValueNoise(int seed, float x, float z)
    {
        int x0 = (int)MathF.Floor(x), z0 = (int)MathF.Floor(z);
        float fx = x - x0, fz = z - z0;
        fx = fx * fx * (3 - 2 * fx);
        fz = fz * fz * (3 - 2 * fz);
        float a = Lattice(seed, x0, z0), b = Lattice(seed, x0 + 1, z0);
        float c = Lattice(seed, x0, z0 + 1), d = Lattice(seed, x0 + 1, z0 + 1);
        return a + (b - a) * fx + (c - a) * fz + (a - b - c + d) * fx * fz;
    }

    private static float Lattice(int seed, int x, int z) => (TerrainGenerator.TreeHash(seed, x, z) >> 40) / (float)(1UL << 24);
}
