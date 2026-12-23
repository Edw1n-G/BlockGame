using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>Surface biomes: they change the top blocks and the plants, not the terrain shape (that stays the node tree's).</summary>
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
    Snowy,

    // The biomes below exist in worlds with GameSettings.MoreBiomes. Each is a part of one above (Biomes.Family) and
    // looks as its file says (BiomeSurface).

    /// <summary>Warm plains: dry grass, scattered flat-topped trees.</summary>
    Savanna,
    /// <summary>The driest desert: red sand over layers of coloured rock.</summary>
    Badlands,
    /// <summary>Warm, wet forest: giant trees over dense undergrowth.</summary>
    Jungle,
    /// <summary>Forest on mud, with drooping trees.</summary>
    Swamp,
    /// <summary>Cool forest in autumn colours.</summary>
    Autumn,
    /// <summary>Meadow with trees in blossom.</summary>
    Blossom
}

/// <summary>
/// Picks a biome per block column from two smooth 2D noise fields (temperature and moisture) that vary over a few
/// hundred blocks. Pure and deterministic per seed and position, cheap enough to evaluate per column.
/// </summary>
public static class Biomes
{
    /// <summary>Blocks per noise cell: biome regions are roughly this size.</summary>
    public const float TemperatureScale = 384f, MoistureScale = 288f, VarietyScale = 448f;

    /// <summary>The biome in worlds without <see cref="IWorldSettings.MoreBiomes"/>.</summary>
    public static Biome At(int seed, int x, int z)
    {
        float temperature = Fractal(seed, x / TemperatureScale, z / TemperatureScale);
        float moisture = Fractal(seed ^ 0x5bd1e995, x / MoistureScale, z / MoistureScale);
        return Classify(temperature, moisture);
    }

    /// <summary>The biome of a column in the world these settings describe.</summary>
    public static Biome At(IWorldSettings settings, int x, int z)
    {
        if (!settings.Biomes) return Biome.Meadow;
        int seed = settings.Seed;
        if (!settings.MoreBiomes) return At(seed, x, z);
        float temperature = Fractal(seed, x / TemperatureScale, z / TemperatureScale);
        float moisture = Fractal(seed ^ 0x5bd1e995, x / MoistureScale, z / MoistureScale);
        var family = Classify(temperature, moisture);
        if (family == Biome.Snowy) return family;
        if (family == Biome.Forest && temperature > 0.57f) return Biome.Jungle;
        // The split follows a field of its own: more bands of the same two would only give narrow strips.
        if (Fractal(seed ^ 0x2C1B3C6D, x / VarietyScale, z / VarietyScale) < 0.5f) return family;
        return family switch
        {
            Biome.Desert => Biome.Badlands,
            Biome.Plains => Biome.Savanna,
            Biome.Meadow => Biome.Blossom,
            _ => temperature < 0.47f ? Biome.Autumn : Biome.Swamp
        };
    }

    /// <summary>The first five are their own family; the others are parts of one of them and take over its houses, people, weather and sounds.</summary>
    public static Biome Family(Biome biome) => biome switch
    {
        Biome.Savanna => Biome.Plains,
        Biome.Badlands => Biome.Desert,
        Biome.Jungle or Biome.Swamp or Biome.Autumn => Biome.Forest,
        Biome.Blossom => Biome.Meadow,
        _ => biome
    };

    /// <summary>The biomes a content file means: a name also stands for the family's other members, which may be named alone, too.</summary>
    public static HashSet<Biome> Named(IEnumerable<Biome> names)
    {
        var named = names.ToHashSet();
        named.UnionWith(Enum.GetValues<Biome>().Where(b => named.Contains(Family(b))).ToList());
        return named;
    }

    /// <summary>Temperature and moisture in 0..1 to a biome family. Thresholds give each biome a few tens of percent of the map.</summary>
    public static Biome Classify(float temperature, float moisture)
    {
        if (temperature < 0.36f) return Biome.Snowy;
        if (temperature > 0.6f && moisture < 0.47f) return Biome.Desert;
        if (moisture > 0.56f) return Biome.Forest;
        if (moisture < 0.44f) return Biome.Plains;
        return Biome.Meadow;
    }

    /// <summary>One column in this many tries to grow a tree; 0 means none.</summary>
    public static int TreeChance(Biome biome) => Family(biome) switch
    {
        Biome.Forest => 14,
        Biome.Plains => 200,
        Biome.Snowy => 90,
        Biome.Desert => 0,
        _ => TerrainGenerator.TreeChance
    };

    /// <summary>One column in this many tries to grow a bush; 0 means none.</summary>
    public static int BushChance(Biome biome) => Family(biome) switch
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
