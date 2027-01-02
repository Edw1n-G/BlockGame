using System.Numerics;
using System.Runtime.CompilerServices;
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

    // Each biome below belongs to the family of one above (Biomes.Family) and looks as its file says (BiomeSurface).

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
    Blossom,
    /// <summary>Cold, open land around the snow: pale grass, patches of snow, single small trees.</summary>
    Tundra,
    /// <summary>The far lands of a planet: dusky grass under dark and dead trees. Only there, whatever the climate.</summary>
    Gloom
}

/// <summary>
/// How much of each biome a column has; the shares add up to 1. Inside a biome it is that one alone, towards a border
/// the neighbour comes in gradually, so a dense forest thins out before the open meadow begins.
/// </summary>
public struct BiomeMix
{
    [InlineArray(13)]
    private struct Shares { private float _first; }

    private Shares _shares;
    private uint _present;

    public static implicit operator BiomeMix(Biome biome)
    {
        var mix = new BiomeMix();
        mix.Add(biome, 1);
        return mix;
    }

    internal void Add(Biome biome, float share)
    {
        if (share <= 0) return;
        _shares[(int)biome] += share;
        _present |= 1u << (int)biome;
    }

    public readonly float this[Biome biome] => _shares[(int)biome];

    /// <summary>The mean of a value every biome has, by share.</summary>
    /// <param name="values">Indexed by biome.</param>
    public readonly float Mean(ReadOnlySpan<float> values)
    {
        float sum = 0;
        for (uint left = _present; left != 0; left &= left - 1)
        {
            int biome = BitOperations.TrailingZeroCount(left);
            sum += _shares[biome] * values[biome];
        }
        return sum;
    }
}

/// <summary>
/// Picks a biome per block column from smooth 2D noise fields that vary over a few hundred blocks: temperature, moisture
/// and variety, which chooses between two biomes of the same climate. The biomes are laid out so that only fitting ones
/// meet: from cold to hot snow, tundra, then forest, meadow and grassland, then jungle and savanna, and desert only
/// behind savanna. Pure and deterministic per seed and position, cheap enough to evaluate per column.
/// </summary>
public static class Biomes
{
    /// <summary>Blocks per noise cell: biome regions are roughly this size.</summary>
    public const float TemperatureScale = 384f, MoistureScale = 288f, VarietyScale = 448f;

    // Temperatures where one biome gives way to the next.
    private const float SnowBelow = 0.325f, TundraBelow = 0.4f, AutumnBelow = 0.47f, SwampAbove = 0.495f,
        BlossomBelow = 0.545f, SavannaAbove = 0.55f, JungleAbove = 0.57f, DesertAbove = 0.61f;
    // Moistures.
    private const float PlainsBelow = 0.44f, DesertBelow = 0.47f, SavannaBelow = 0.52f, ForestAbove = 0.56f;
    /// <summary>How far to both sides of such a threshold the plants of two biomes mix. A few dozen blocks on the map.</summary>
    private const float Blend = 0.065f;
    /// <summary>How far the ground strays over a threshold, in patches of <see cref="FringeScale"/> blocks.</summary>
    private const float Fringe = 0.03f, FringeScale = 9f;

    private static float TemperatureAt(int seed, int x, int z) => Fractal(seed, x / TemperatureScale, z / TemperatureScale);
    private static float MoistureAt(int seed, int x, int z) => Fractal(seed ^ 0x5bd1e995, x / MoistureScale, z / MoistureScale);
    private static float VarietyAt(int seed, int x, int z) => Fractal(seed ^ 0x2C1B3C6D, x / VarietyScale, z / VarietyScale);

    /// <summary>The biome of a column in the world these settings describe.</summary>
    public static Biome At(IWorldSettings settings, int x, int z) => settings.Biomes ? At(settings.Seed, x, z) : Biome.Meadow;

    /// <summary>The biome of a column: what decides houses, animals, weather and rock.</summary>
    public static Biome At(int seed, int x, int z) => new Sampler(seed, true).At(x, z);

    /// <summary>
    /// The biome whose ground covers a column. The same as <see cref="At(IWorldSettings, int, int)"/> except near a
    /// border, where the two grounds reach into each other in patches instead of meeting in a line.
    /// </summary>
    public static Biome GroundAt(IWorldSettings settings, int x, int z) => new Sampler(settings.Seed, settings.Biomes).GroundAt(x, z);

    /// <summary>The biomes whose plants grow at a column.</summary>
    public static BiomeMix MixAt(IWorldSettings settings, int x, int z)
    {
        if (!settings.Biomes) return Biome.Meadow;
        return Mix(TemperatureAt(settings.Seed, x, z), MoistureAt(settings.Seed, x, z), VarietyAt(settings.Seed, x, z));
    }

    /// <summary>
    /// The first five are their own family; the others belong to one of them and take over its houses, people, weather
    /// and sounds.
    /// </summary>
    public static Biome Family(Biome biome) => biome switch
    {
        Biome.Savanna => Biome.Plains,
        Biome.Badlands => Biome.Desert,
        Biome.Jungle or Biome.Swamp or Biome.Autumn or Biome.Gloom => Biome.Forest,
        Biome.Blossom => Biome.Meadow,
        Biome.Tundra => Biome.Snowy,
        _ => biome
    };

    /// <summary>The biomes a content file means: a name also stands for the family's other members, which may be named alone, too.</summary>
    public static HashSet<Biome> Named(IEnumerable<Biome> names)
    {
        var named = names.ToHashSet();
        named.UnionWith(Enum.GetValues<Biome>().Where(b => named.Contains(Family(b))).ToList());
        return named;
    }

    /// <summary>The biome of a climate, each value in 0..1. <see cref="Mix"/> makes the same choices gradually.</summary>
    public static Biome Classify(float temperature, float moisture, float variety) => Classify(temperature, moisture, variety >= 0.5f);

    private static Biome Classify(float temperature, float moisture, bool second)
    {
        if (temperature < SnowBelow) return Biome.Snowy;
        if (temperature < TundraBelow) return Biome.Tundra;
        if (temperature >= DesertAbove && moisture < DesertBelow) return second ? Biome.Badlands : Biome.Desert;
        if (temperature >= SavannaAbove && moisture < SavannaBelow) return Biome.Savanna;
        if (moisture < PlainsBelow) return Biome.Plains;
        if (moisture < ForestAbove) return second && temperature < BlossomBelow ? Biome.Blossom : Biome.Meadow;
        if (temperature >= JungleAbove) return Biome.Jungle;
        if (!second) return Biome.Forest;
        return temperature < AutumnBelow ? Biome.Autumn : temperature >= SwampAbove ? Biome.Swamp : Biome.Forest;
    }

    /// <summary><see cref="Classify"/> with every threshold as a slope: shares instead of one answer.</summary>
    public static BiomeMix Mix(float temperature, float moisture, float variety)
    {
        var mix = new BiomeMix();
        float left = 1;
        // Gives the biome its part of what the ones before it left.
        void Take(Biome biome, float part)
        {
            mix.Add(biome, left * part);
            left *= 1 - part;
        }

        float second = Above(variety, 0.5f);
        Take(Biome.Snowy, 1 - Above(temperature, SnowBelow));
        Take(Biome.Tundra, 1 - Above(temperature, TundraBelow));
        float desert = Above(temperature, DesertAbove) * (1 - Above(moisture, DesertBelow));
        mix.Add(Biome.Badlands, left * desert * second);
        mix.Add(Biome.Desert, left * desert * (1 - second));
        left *= 1 - desert;
        Take(Biome.Savanna, Above(temperature, SavannaAbove) * (1 - Above(moisture, SavannaBelow)));
        Take(Biome.Plains, 1 - Above(moisture, PlainsBelow));
        float open = 1 - Above(moisture, ForestAbove);
        float blossom = second * (1 - Above(temperature, BlossomBelow));
        mix.Add(Biome.Blossom, left * open * blossom);
        mix.Add(Biome.Meadow, left * open * (1 - blossom));
        left *= 1 - open;
        Take(Biome.Jungle, Above(temperature, JungleAbove));
        Take(Biome.Autumn, second * (1 - Above(temperature, AutumnBelow)));
        Take(Biome.Swamp, second * Above(temperature, SwampAbove));
        mix.Add(Biome.Forest, left);
        return mix;
    }

    // 0 well below the threshold, 1 well above it.
    private static float Above(float value, float threshold)
    {
        float t = Math.Clamp((value - threshold) / (2 * Blend) + 0.5f, 0, 1);
        return t * t * (3 - 2 * t);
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

    private static float Fractal(int seed, float x, float z)
    {
        Cell low = default, high = default;
        return Fractal(ref low, ref high, seed, x, z);
    }

    // Two octaves of value noise, 0..1.
    private static float Fractal(ref Cell low, ref Cell high, int seed, float x, float z) =>
        (low.At(seed, x, z) * 2f + high.At(seed + 101, x * 3.1f + 17.3f, z * 3.1f - 5.7f)) / 3f;

    /// <summary>A cell of value noise with its corners, which are most of the work: kept while the positions stay in it.</summary>
    internal struct Cell
    {
        private int _x, _z;
        private bool _filled;
        private float _a, _b, _c, _d;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float At(int seed, float x, float z)
        {
            float x0 = MathF.Floor(x), z0 = MathF.Floor(z), fx = x - x0, fz = z - z0;
            if (!_filled || (int)x0 != _x || (int)z0 != _z) Fill(seed, (int)x0, (int)z0);
            fx = fx * fx * (3 - 2 * fx);
            fz = fz * fz * (3 - 2 * fz);
            return _a + (_b - _a) * fx + (_c - _a) * fz + (_a - _b - _c + _d) * fx * fz;
        }

        private void Fill(int seed, int x, int z)
        {
            (_filled, _x, _z) = (true, x, z);
            (_a, _b, _c, _d) = (Lattice(seed, x, z), Lattice(seed, x + 1, z), Lattice(seed, x, z + 1), Lattice(seed, x + 1, z + 1));
        }
    }

    /// <summary>
    /// Asks for the biomes of many columns near each other, several times faster than one by one and with the same
    /// answers. Changes with every question, so it must not be copied or read-only.
    /// </summary>
    internal struct Sampler(int seed, bool biomes)
    {
        // Two octaves each.
        private Cell _temperature, _temperature2, _moisture, _moisture2, _variety, _variety2, _fringe;

        /// <summary><see cref="Biomes.At(IWorldSettings, int, int)"/></summary>
        public Biome At(int x, int z) => biomes ? At(x, z, 0) : Biome.Meadow;

        /// <summary><see cref="Biomes.GroundAt"/></summary>
        public Biome GroundAt(int x, int z) =>
            biomes ? At(x, z, (_fringe.At(seed ^ 0x71F3, x / FringeScale, z / FringeScale) * 2 - 1) * Fringe) : Biome.Meadow;

        // Classify with only the noise it needs: the fields are most of the cost, and many climates leave no choice.
        private Biome At(int x, int z, float stray)
        {
            float temperature = Fractal(ref _temperature, ref _temperature2, seed, x / TemperatureScale, z / TemperatureScale) + stray;
            if (temperature < TundraBelow) return Classify(temperature, 0, false);
            float moisture = Fractal(ref _moisture, ref _moisture2, seed ^ 0x5bd1e995, x / MoistureScale, z / MoistureScale) + stray;
            Biome first = Classify(temperature, moisture, false), second = Classify(temperature, moisture, true);
            return first == second || Fractal(ref _variety, ref _variety2, seed ^ 0x2C1B3C6D, x / VarietyScale, z / VarietyScale) + stray < 0.5f ? first : second;
        }
    }

    private static float Lattice(int seed, int x, int z) => (TerrainGenerator.TreeHash(seed, x, z) >> 40) / (float)(1UL << 24);
}
