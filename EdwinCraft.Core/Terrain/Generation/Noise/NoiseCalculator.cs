using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using System;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>Owns a native FastNoise node and generates density grids for terrain.</summary>
public class NoiseCalculator : IDisposable
{
    private static readonly Lazy<NoiseCalculator> _fallbackInstance = new(() => new NoiseCalculator());
    /// <summary>Resolves the active context's calculator, falling back to a default instance.</summary>
    public static NoiseCalculator Instance =>
        EngineContext.Current?.NoiseCalculator ?? _fallbackInstance.Value;
    
    private FastNoise? _Node;
    internal uint ActiveFeatureSet => _Node?.GetActiveFeatureSet()
        ?? throw new ObjectDisposedException(nameof(NoiseCalculator));
    private readonly GameSettings? _settings;
    private readonly string? _customWorldtype;
    private readonly int? _customSeed;
    
    public NoiseCalculator(GameSettings? settings = null)
    {
        _settings = settings;
        SetNoiseParameters();
    }

    public NoiseCalculator(string worldtype, int seed)
    {
        _customWorldtype = worldtype;
        _customSeed = seed;
        SetNoiseParameters();
    }
    
    public void Dispose()
    {
        _Node?.Dispose();
        _Node = null;
    }

    private void SetNoiseParameters()
    {
        string nodeTree = _customWorldtype ?? _settings?.Worldtype ?? GameSettings.Current.Worldtype;
        _Node = FastNoise.FromEncodedNodeTree(nodeTree);
    }

    /// <summary>Allocates a density grid in x-fastest order; step size is the world-space distance between samples.</summary>
    public float[] GetNoiseValues(int startX, int startY, int startZ, int sizeX, int sizeY, int sizeZ, int stepSize = 1)
    {
        int totalCount = sizeX * sizeY * sizeZ;
        float[] noiseOutput = new float[totalCount];
        FillNoiseValues(noiseOutput, startX, startY, startZ, sizeX, sizeY, sizeZ, stepSize);
        return noiseOutput;
    }

    // The caller owns the buffer. Native generation completes synchronously and fills the grid.
    internal void FillNoiseValues(Span<float> noiseOutput, int startX, int startY, int startZ,
        int sizeX, int sizeY, int sizeZ, int stepSize = 1)
    {
        if (_Node == null) SetNoiseParameters();
        if (stepSize < 1) stepSize = 1;

        int seed = _customSeed ?? _settings?.Seed ?? GameSettings.Current.Seed;

        _Node!.GenUniformGrid3D(
            noiseOutput,
            startX,
            startY,
            startZ,
            sizeX,
            sizeY,
            sizeZ,
            stepSize,
            stepSize,
            stepSize,
            seed);

    }
}
