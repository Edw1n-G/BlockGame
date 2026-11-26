namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>Resolves the noise calculator for the active engine context.</summary>
public static class WorldtypeNoiseCalculator
{
    public static NoiseCalculator Instance => NoiseCalculator.Instance;
}
