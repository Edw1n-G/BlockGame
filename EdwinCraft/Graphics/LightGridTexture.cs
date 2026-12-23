using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// Keeps the <see cref="LightGrid"/> around the player up to date and on the graphics card, where <c>light_grid.glsl</c>
/// reads it. A worker computes it anew when the player enters another chunk or a chunk of it changes; until that is done
/// the last one stays. Graphics thread only, but for the job.
/// </summary>
public sealed class LightGridTexture : IDisposable
{
    // Every shader that includes light_grid.glsl reads it.
    private const string ShaderName = "uLightGridCells";
    /// <summary>How far around the player the grid counts, in blocks: to its nearest side when the player is as far from the middle as can be.</summary>
    private const float MaxReach = LightGrid.Size / 2 - ChunkData.ChunkSize / 2 - 2;

    private readonly Gpu _gpu;
    private readonly GpuTexture _texture;
    private readonly LightGrid _grid = new();
    private ChunkCoord? _shown, _asked;
    private bool _changed;
    private volatile bool _working, _finished;

    public LightGridTexture(Gpu gpu)
    {
        _gpu = gpu;
        _texture = new(gpu, Format.B4G4R4A4UnormPack16, LightGrid.Size, LightGrid.Size, Sampling.Linear, depth: LightGrid.Size);
        gpu.SharedTextures[ShaderName] = _texture;
    }

    /// <summary>Asks for a new grid where needed and tells <paramref name="light"/> where the present one is.</summary>
    /// <param name="changed">Chunks whose mesh changed since the last call.</param>
    /// <param name="origin">The viewing camera.</param>
    internal void Update(ChunkProvider provider, IReadOnlyList<ChunkCoord> changed, Vector3 player, in CameraOrigin origin, SceneLight light)
    {
        if (_finished)
        {
            _finished = _working = false;
            _texture.WriteSlices<ushort>(_grid.Cells, 0, LightGrid.Size);
            _shown = _grid.Corner;
        }
        var corner = LightGrid.CornerAround(player);
        int above = provider.Settings.VerticalRenderDistance;
        foreach (var coord in changed)
            _changed |= coord.LodLevel == 0 && coord.Y >= corner.Y && Within(coord.X - corner.X) && Within(coord.Z - corner.Z);
        if ((_changed || _asked != corner) && !_working && provider.JobScheduler is { } jobs)
        {
            (_asked, _changed, _working) = (corner, false, true);
            if (!jobs.Enqueue(new Job(this, corner, above), JobPriority.Interactive)) _working = false;
        }
        if (_shown is not { } shown) return;
        const float half = LightGrid.Size / 2;
        var middle = WorldWrap.NearestImage(new Vector3(shown.X, shown.Y, shown.Z) * ChunkData.ChunkSize + new Vector3(half), player);
        var away = Vector3.Abs(player - middle);
        light.GridCorner = origin.Relative(middle - new Vector3(half));
        light.GridCenter = origin.Relative(player);
        // Less while the grid lags behind a fast player, and nothing after a jump to another place.
        light.GridReach = Math.Clamp(half - 2 - MathF.Max(away.X, MathF.Max(away.Y, away.Z)), 0, MaxReach);

        static bool Within(int difference) => (uint)WorldWrap.ChunkDelta(difference, 0) < LightGrid.Chunks;
    }

    private sealed class Job(LightGridTexture owner, ChunkCoord corner, int above) : IJob
    {
        public void Execute(JobContext context)
        {
            owner._grid.Compute(corner, above, context.Provider.GetChunkData, context.BlockRegistry);
            owner._finished = true;
        }

        public void Discard(JobContext? context) => owner._working = false;
    }

    public void Dispose()
    {
        _gpu.SharedTextures.Remove(ShaderName);
        _texture.Dispose();
    }
}
