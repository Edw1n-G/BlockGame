using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>
/// Which biome lies where in one world, and what falls from its sky: from the climate of its planet, else from
/// <see cref="Biomes"/> with a snow line that is the same everywhere. Thread safe.
/// </summary>
/// <param name="climate">Null in a world without a planet.</param>
public sealed class BiomeMap(IWorldSettings settings, PlanetClimate? climate = null)
{
    /// <summary>The climate of the planet; null in a world without one.</summary>
    public PlanetClimate? Climate => climate;

    /// <summary>The biome of a column: what decides houses, animals, weather and rock.</summary>
    public Biome At(int x, int z) => climate?.BiomeAt(x, z) ?? Biomes.At(settings, x, z);

    /// <summary>Above this height snow falls and stays at a column, whatever its biome.</summary>
    public float SnowLineAt(int x, int z) => climate?.SnowLineAt(x, z) ?? TerrainGenerator.SnowLine;

    /// <summary>What a shower brings to a place.</summary>
    public PrecipitationKind PrecipitationAt(Vector3 place)
    {
        int x = (int)MathF.Floor(place.X), z = (int)MathF.Floor(place.Z);
        return climate is null ? Precipitation.At(At(x, z), place.Y)
            : place.Y > climate.SnowLineAt(x, z) ? PrecipitationKind.Snow
            : Biomes.Family(At(x, z)) == Biome.Desert ? PrecipitationKind.None : PrecipitationKind.Rain;
    }

    /// <summary>The same as a struct that asks for many columns near each other with less work.</summary>
    internal Sampler Near() => new(this, settings);

    /// <summary>Changes with every question, so it must not be copied or read-only.</summary>
    internal struct Sampler(BiomeMap map, IWorldSettings settings)
    {
        private readonly bool _planet = map.Climate is not null;
        private Biomes.Sampler _biomes = new(settings.Seed, settings.Biomes);
        private PlanetClimate.Sampler _climate = map.Climate is { } climate ? new(climate) : default;

        public Biome At(int x, int z) => _planet ? _climate.BiomeAt(x, z) : _biomes.At(x, z);

        public GroundCover GroundAt(int x, int z) => _planet ? _climate.GroundAt(x, z) : new(_biomes.GroundAt(x, z), TerrainGenerator.SnowLine, 0, true);
    }
}
