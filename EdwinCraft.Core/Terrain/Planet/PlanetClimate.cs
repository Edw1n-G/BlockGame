using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What covers the ground of a column on a planet.</summary>
/// <param name="Biome">Whose blocks lie there. Never <see cref="Biome.Snowy"/>: snow follows from the height.</param>
/// <param name="SnowLine">Above this height snow stays.</param>
/// <param name="Slope">Blocks up per block.</param>
/// <param name="Shore">Whether low ground is a beach, being so near to the sea.</param>
internal readonly record struct GroundCover(Biome Biome, float SnowLine, float Slope, bool Shore)
{
    /// <summary>From this slope on the rock lies bare; snow holds a little longer.</summary>
    private const float BareFrom = 0.8f, BareSnowFrom = 1.15f, ThinSoilFrom = 0.45f;

    /// <summary>Whether rock lies right below the top blocks instead of earth.</summary>
    public bool HasThinSoil => Slope > ThinSoilFrom;

    /// <summary>Whether rock lies on top, too.</summary>
    public bool IsBare(int y) => Slope > (y > SnowLine ? BareSnowFrom : BareFrom);
}

/// <summary>
/// Turns the values of the <see cref="PlanetAtlas"/> into what a place looks like. Nothing here is drawn as a region: snow
/// lies where it is cold enough at that height, sand where it is hot and dry, and forest is where trees like to grow. The
/// name of a <see cref="Biome"/> only sums that up, for houses, sounds and other content that asks for one. Thread safe.
/// </summary>
public sealed class PlanetClimate
{
    /// <summary>Below this many degrees snow stays; up to the second it lies in patches between pale grass.</summary>
    public const float SnowBelow = -1, TundraBelow = 3;
    /// <summary>At least this warm and drier than this: desert. Savanna lies around it.</summary>
    public const float DesertWarmth = 15, DesertMoisture = 0.28f;
    private const float SavannaWarmth = 18, SavannaMoisture = 0.7f, PlainsMoisture = 0.55f, JungleWarmth = 20, JungleMoisture = 1.1f;
    /// <summary>Flat ground wetter than this is a swamp where it is not cold.</summary>
    public const float SwampMoisture = 1.7f;
    private const float SwampWarmth = 6, SwampSlope = 0.1f;
    /// <summary>With at least this chance of a tree per 8×8 blocks a place is a forest.</summary>
    public const float ForestTrees = 0.25f;
    // Bare even where snow lies.
    private const float CliffSlope = 1.5f;
    // How often red and yellow deserts change around the planet.
    private const int RedCells = 14;

    // How far the ground strays over a border, in patches of FringeLength blocks, so that none is a line.
    private const float FringeLength = 9, StrayWarmth = 0.8f, StrayMoisture = 0.05f, StraySlope = 0.1f, StrayBlocks = 14, StrayShore = 0.2f;

    private readonly PlanetAtlas _atlas;
    private readonly PlanetFlora _trees;

    /// <param name="trees">All trees of the world.</param>
    public PlanetClimate(PlanetAtlas atlas, IReadOnlyList<TreeSpecies> trees)
    {
        _atlas = atlas;
        _trees = new PlanetFlora(atlas, trees, sumsOnly: true);
    }

    public PlanetAtlas Atlas => _atlas;

    /// <summary>What a column is called.</summary>
    public Biome BiomeAt(int x, int z) => new Sampler(this).BiomeAt(x, z);

    /// <summary>The height above which it is cold enough for snow at a column.</summary>
    public float SnowLineAt(int x, int z) => new Sampler(this).SnowLineAt(x, z);

    /// <summary>Whether low ground at a column is a beach.</summary>
    internal bool IsShoreAt(int x, int z) => new Sampler(this).IsShoreAt(x, z);

    /// <summary>What a column is like for animals.</summary>
    public LocalValues ValuesAt(int x, int z) => new(_atlas.Temperature(x, z), _atlas.Moisture(x, z),
        _atlas.SlopeAt(_atlas.Grid.PointAt(x, z)), _atlas.Magic(x, z), _trees.TotalAt(_atlas.Grid.PointAt(x, z)), _atlas.Relief.GloomAt(x, z));

    /// <summary>The biome that follows from the weather alone, without what grows there; forests come out as meadows.</summary>
    internal static Biome Classify(float temperature, float moisture, float slope, bool red)
    {
        if (temperature < SnowBelow) return Biome.Snowy;
        if (temperature < TundraBelow) return Biome.Tundra;
        if (temperature > DesertWarmth && moisture < DesertMoisture) return red ? Biome.Badlands : Biome.Desert;
        if (temperature > SavannaWarmth && moisture < SavannaMoisture) return Biome.Savanna;
        if (moisture < PlainsMoisture) return Biome.Plains;
        if (temperature > JungleWarmth && moisture > JungleMoisture) return Biome.Jungle;
        if (temperature > SwampWarmth && moisture > SwampMoisture && slope < SwampSlope) return Biome.Swamp;
        return Biome.Meadow;
    }

    internal static bool IsRed(PlanetAtlas atlas, float x, float z)
    {
        int period = atlas.Grid.Period;
        return PlanetNoise.Fractal((x + period / 2f) / period, (z + period / 2f) / period, RedCells, 2, atlas.Seed + 940) > 0.08f;
    }

    // Temperature at the ground, temperature at sea level, moisture and slope.
    private Vector4 PointValues(int point)
    {
        float temperature = _atlas.TemperatureAt(point);
        return new Vector4(temperature, temperature + Climate.Lapse * MathF.Max(0, _atlas.HeightAt(point)), _atlas.MoistureAt(point), _atlas.SlopeAt(point));
    }

    private float Sea(int column, int row) => _atlas.IsSea(_atlas.Grid.At(column, row)) ? 1 : 0;

    /// <summary>
    /// Asks for many columns near each other with less work than one by one, and with the same answers. Changes with every
    /// question, so it must not be copied or read-only.
    /// </summary>
    internal struct Sampler(PlanetClimate climate)
    {
        // The four points of the map around the last column.
        private int _left = int.MinValue, _top;
        private Vector4 _a, _b, _c, _d;
        // 1 at those that are sea.
        private Vector4 _sea;
        private Biomes.Cell _fringe;

        public Biome BiomeAt(int x, int z)
        {
            var here = ValuesAt(x, z);
            return Named(here.X, here.Z, here.W, x, z);
        }

        public float SnowLineAt(int x, int z) => LineOf(ValuesAt(x, z).Y);

        public GroundCover GroundAt(int x, int z)
        {
            var here = ValuesAt(x, z);
            float stray = Stray(x, z);
            var biome = Named(MathF.Max(here.X + stray * StrayWarmth, SnowBelow), here.Z + stray * StrayMoisture, here.W, x + stray * StrayBlocks, z - stray * StrayBlocks);
            // Cliffs are too narrow for the map to know their slope.
            float slope = climate._atlas.Relief.IsBare(x, z) ? MathF.Max(here.W, CliffSlope) : here.W + stray * StraySlope;
            return new GroundCover(biome, LineOf(here.Y + stray * StrayWarmth), slope, IsShore(x, z, stray));
        }

        public bool IsShoreAt(int x, int z)
        {
            ValuesAt(x, z);
            return IsShore(x, z, Stray(x, z));
        }

        private float Stray(int x, int z) => _fringe.At(climate._atlas.Seed ^ 0x71F3, x / FringeLength, z / FringeLength) * 2 - 1;

        // Of the points last asked for.
        private readonly bool IsShore(int x, int z, float stray)
        {
            if (_sea == Vector4.Zero) return false;
            var grid = climate._atlas.Grid;
            float right = (x + grid.Period / 2f) / grid.Spacing - 0.5f - _left, down = (z + grid.Period / 2f) / grid.Spacing - 0.5f - _top;
            float near = Vector4.Dot(_sea, new Vector4((1 - right) * (1 - down), right * (1 - down), (1 - right) * down, right * down));
            return near > StrayShore * (1 + stray) / 2;
        }

        private static float LineOf(float atSeaLevel) => (atSeaLevel - SnowBelow) / Climate.Lapse;

        private readonly Biome Named(float temperature, float moisture, float slope, float x, float z)
        {
            var atlas = climate._atlas;
            bool red = temperature > DesertWarmth && moisture < DesertMoisture && IsRed(atlas, x, z);
            var biome = Classify(temperature, moisture, slope, red);
            // Deserts, ice and swamps stay what they are, only darker.
            if (biome is not (Biome.Meadow or Biome.Plains or Biome.Savanna or Biome.Jungle)) return biome;
            if (atlas.Relief.GloomAt(x, z) > 0.5f) return Biome.Gloom;
            if (biome is Biome.Savanna or Biome.Jungle) return biome;
            int point = atlas.Grid.PointAt(x, z);
            return climate._trees.LandAt(point) ?? (climate._trees.TotalAt(point) >= ForestTrees ? Biome.Forest : biome);
        }

        private Vector4 ValuesAt(int x, int z)
        {
            var grid = climate._atlas.Grid;
            float column = (x + grid.Period / 2f) / grid.Spacing - 0.5f, row = (z + grid.Period / 2f) / grid.Spacing - 0.5f;
            int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
            if (left != _left || top != _top)
            {
                (_left, _top) = (left, top);
                _a = climate.PointValues(grid.At(left, top));
                _b = climate.PointValues(grid.At(left + 1, top));
                _c = climate.PointValues(grid.At(left, top + 1));
                _d = climate.PointValues(grid.At(left + 1, top + 1));
                _sea = new Vector4(climate.Sea(left, top), climate.Sea(left + 1, top), climate.Sea(left, top + 1), climate.Sea(left + 1, top + 1));
            }
            return Vector4.Lerp(Vector4.Lerp(_a, _b, column - left), Vector4.Lerp(_c, _d, column - left), row - top);
        }
    }
}
