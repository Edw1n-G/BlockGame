using EdwinCraft.Core.Settings;
using System;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>Owns a native FastNoise node and generates density grids for terrain.</summary>
public class NoiseCalculator : IDisposable
{
    private volatile FastNoise? _Node;
    // Computes the same as the node, but only what is needed; null when the tree is not built like the one it is made for.
    private volatile TerrainNoise? _terrain;
    // Replaced nodes stay alive until disposal because worker threads may still be sampling them.
    private readonly List<FastNoise> _retired = new();
    internal uint ActiveFeatureSet => _Node?.GetActiveFeatureSet()
        ?? throw new ObjectDisposedException(nameof(NoiseCalculator));
    private readonly IWorldSettings? _settings;
    private readonly string? _customWorldtype;
    private readonly int? _customSeed;
    
    /// <param name="settings">Seed and world graph; null uses the defaults, never another engine's settings.</param>
    public NoiseCalculator(IWorldSettings? settings = null)
    {
        _settings = settings ?? new GameSettings();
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
        lock (_retired)
        {
            foreach (var node in _retired) node.Dispose();
            _retired.Clear();
        }
    }

    /// <summary>
    /// Switches to another encoded node tree (for live editing). Returns false and keeps the current
    /// tree when the string does not decode. Chunks generated before the switch keep the old terrain.
    /// </summary>
    public bool TrySetNodeTree(string encodedNodeTree)
    {
        if (string.IsNullOrWhiteSpace(encodedNodeTree)) return false;
        var node = FastNoise.FromEncodedNodeTree(encodedNodeTree);
        if (node == null) return false;
        var old = _Node;
        // Without it first, so no chunk mixes the old noise with the new tree.
        _terrain = null;
        _Node = node;
        _terrain = TerrainNoise.TryCreate(encodedNodeTree);
        CurrentNodeTree = encodedNodeTree;
        if (old != null) lock (_retired) _retired.Add(old);
        return true;
    }

    /// <summary>True when the string decodes to a FastNoise2 node tree.</summary>
    public static bool IsValidNodeTree(string? encodedNodeTree)
    {
        if (string.IsNullOrWhiteSpace(encodedNodeTree)) return false;
        using var node = FastNoise.FromEncodedNodeTree(encodedNodeTree);
        return node != null;
    }

    private string? _currentNodeTree;

    /// <summary>The encoded tree the terrain is generated from: the world type, or the last tree set live.</summary>
    public string CurrentNodeTree
    {
        get => _currentNodeTree ?? _customWorldtype ?? _settings?.Worldtype ?? GameSettings.DefaultWorldtype;
        private set => _currentNodeTree = value;
    }

    private void SetNoiseParameters()
    {
        _Node = FastNoise.FromEncodedNodeTree(CurrentNodeTree);
        _terrain = TerrainNoise.TryCreate(CurrentNodeTree);
    }

    /// <summary>Allocates a density grid in x-fastest order; step size is the world-space distance between samples.</summary>
    public float[] GetNoiseValues(int startX, int startY, int startZ, int sizeX, int sizeY, int sizeZ, int stepSize = 1)
    {
        int totalCount = sizeX * sizeY * sizeZ;
        float[] noiseOutput = new float[totalCount];
        FillNoiseValues(noiseOutput, startX, startY, startZ, sizeX, sizeY, sizeZ, stepSize);
        return noiseOutput;
    }

    /// <summary>Fills a density grid of the caller. <paramref name="use"/> tells how much of it has to be exact.</summary>
    internal void FillNoiseValues(Span<float> noiseOutput, int startX, int startY, int startZ,
        int sizeX, int sizeY, int sizeZ, int stepSize = 1, DensityUse use = DensityUse.Exact)
    {
        if (_Node == null) SetNoiseParameters();
        if (stepSize < 1) stepSize = 1;

        int seed = _customSeed ?? _settings?.Seed ?? 1;
        var grid = new SampleGrid(startX, startY, startZ, sizeX, sizeY, sizeZ, stepSize);
        if (_terrain is { } terrain && terrain.Fits(grid))
        {
            terrain.Fill(noiseOutput, grid, seed, use);
            return;
        }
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

    // About what a chunk of single blocks is computed from.
    private static readonly SampleGrid ChunkGrid = new(0, 0, 0, 18, 18, 18, 1);

    /// <summary>Samples the density at single positions (block coordinates), for callers that need few scattered values.</summary>
    internal void FillNoiseValues(Span<float> noiseOutput, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z, float offsetX = 0, float offsetZ = 0)
    {
        if (x.Length == 0) return;
        if (_Node == null) SetNoiseParameters();
        int seed = _customSeed ?? _settings?.Seed ?? 1;
        // Must be the noise the chunks get: FastNoise2 differs a little from one processor to the next, so a path or a
        // plant placed with it could miss the ground there.
        if (_terrain is { } terrain && terrain.Fits(ChunkGrid)) terrain.Fill(noiseOutput, x, y, z, offsetX, offsetZ, seed);
        else _Node!.GenPositionArray3D(noiseOutput, x, y, z, offsetX, 0, offsetZ, seed);
    }
}
