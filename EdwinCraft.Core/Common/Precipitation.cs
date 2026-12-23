using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Common;

/// <summary>What falls from the sky during a shower.</summary>
public enum PrecipitationKind : byte { None, Rain, Snow }

/// <summary>Which kind falls where. It follows the ground the generator makes, so snow never falls on grass nor rain on snow.</summary>
public static class Precipitation
{
    public static PrecipitationKind At(Biome biome, float y) =>
        biome == Biome.Snowy || y > TerrainGenerator.SnowLine ? PrecipitationKind.Snow
        : Biomes.Family(biome) == Biome.Desert ? PrecipitationKind.None
        : PrecipitationKind.Rain;
}
