using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// Keeps the light around the player up to date and on the graphics card, where <c>light_grid.glsl</c> reads it: the
/// <see cref="LightGrid"/> close by, and three cubes of <see cref="FarSkyLight"/> that reach some 220, 700 and
/// 1,650 blocks.
/// Graphics thread only, but for the jobs.
/// </summary>
public sealed class LightGridTexture : IDisposable
{
    /// <summary>Far cubes; the first is made of LOD1 chunks, with cells of 8 blocks, and each has cells twice as large as the one before.</summary>
    internal const int FarCubes = 3;

    private readonly Cube[] _cubes;

    public LightGridTexture(Gpu gpu)
    {
        // Every shader that includes light_grid.glsl reads all of them.
        _cubes = new Cube[1 + FarCubes];
        var fars = Enumerable.Range(1, FarCubes).Select(i => new FarSkyLight((byte)i)).ToArray();
        var near = new LightGrid(fars[0]);
        _cubes[0] = new(gpu, "uLightGridCells", Format.R5G6B5UnormPack16, near, texture => texture.WriteSlices<ushort>(near.Cells, 0, SkyLight.Size));
        for (int i = 1; i <= FarCubes; i++)
        {
            var far = fars[i - 1];
            _cubes[i] = new(gpu, $"uFarSkyCells{i}", Format.R8Unorm, far, texture => texture.WriteSlices<byte>(far.Cells, 0, SkyLight.Size));
        }
    }

    /// <summary>Asks for new light where needed and tells <paramref name="light"/> where the present one is.</summary>
    /// <param name="changed">Chunks whose mesh changed since the last call.</param>
    /// <param name="origin">The viewing camera.</param>
    internal void Update(ChunkProvider provider, IReadOnlyList<ChunkCoord> changed, Vector3 player, in CameraOrigin origin, SceneLight light)
    {
        light.GridCenter = origin.Relative(player);
        // The near cube takes the light from the sides from the first far one.
        if (_cubes[1].HasNews) _cubes[0].Renew();
        for (int i = 0; i < _cubes.Length; i++) light.Grids[i] = _cubes[i].Update(provider, changed, player, origin);
    }

    /// <summary>
    /// One cube and its texture. A worker computes it anew when the player gets nearer to the middle of another place for
    /// it or a chunk of it changes; until that is done the last one stays.
    /// </summary>
    private sealed class Cube : IDisposable
    {
        // While a world loads, far chunks come in with every frame.
        private const double SecondsBetweenFarChanges = 2;

        private readonly Gpu _gpu;
        private readonly string _name;
        private readonly GpuTexture _texture;
        private readonly ILightCube _light;
        private readonly Action<GpuTexture> _upload;
        private ChunkCoord? _shown, _asked;
        private bool _changed, _changedFar;
        private long _started;
        private volatile bool _working, _finished;

        internal Cube(Gpu gpu, string name, Format format, ILightCube light, Action<GpuTexture> upload)
        {
            (_gpu, _name, _light, _upload) = (gpu, name, light, upload);
            _texture = new(gpu, format, SkyLight.Size, SkyLight.Size, Sampling.Linear, depth: SkyLight.Size);
            gpu.SharedTextures[name] = _texture;
        }

        /// <summary>Whether the next <see cref="Update"/> shows something new.</summary>
        internal bool HasNews => _finished;

        /// <summary>Has the cube computed anew with the next <see cref="Update"/>.</summary>
        internal void Renew() => _changed = true;

        /// <summary>The lowest corner relative to the viewing camera, and how far the light counts around the player.</summary>
        internal Vector4 Update(ChunkProvider provider, IReadOnlyList<ChunkCoord> changed, Vector3 player, in CameraOrigin origin)
        {
            if (_finished)
            {
                _finished = _working = false;
                _upload(_texture);
                _shown = _light.Corner;
            }
            var corner = _light.CornerAround(player);
            foreach (var coord in changed)
            {
                if (coord.LodLevel < _light.Level || !Shades(coord, corner)) continue;
                if (coord.LodLevel == 0) _changed = true;
                else _changedFar = true;
            }
            bool due = _changed || _asked != corner || _changedFar && Stopwatch.GetElapsedTime(_started).TotalSeconds > SecondsBetweenFarChanges;
            if (due && !_working && provider.JobScheduler is { } jobs)
            {
                (_asked, _changed, _changedFar, _working, _started) = (corner, false, false, true, Stopwatch.GetTimestamp());
                if (!jobs.Enqueue(new Job(this, corner), JobPriority.Interactive)) _working = false;
            }
            if (_shown is not { } shown) return default;
            int chunk = LodTree.Size(_light.Level);
            // Far cubes know only within this distance of their sides how far one sees from a place.
            float half = _light.Blocks() / 2f, edge = 2 * _light.Blocks() / SkyLight.Size + (_light.Level > 0 ? SkyLight.Range : 0);
            var middle = WorldWrap.NearestImage(new Vector3(shown.X, shown.Y, shown.Z) * chunk + new Vector3(half), player);
            var away = Vector3.Abs(player - middle);
            // To the nearest side when the player is as far from the middle as can be. Less while the cube lags behind a
            // fast player, and nothing after a jump to another place.
            float reach = Math.Clamp(half - edge - MathF.Max(away.X, MathF.Max(away.Y, away.Z)), 0, half - chunk / 2f - edge);
            return new(origin.Relative(middle - new Vector3(half)), reach);
        }

        // Whether a chunk of the cube's level or a coarser one lies in the cube or in what counts above it.
        private bool Shades(ChunkCoord coord, ChunkCoord corner)
        {
            var first = LodTree.ParentOf(corner, coord.LodLevel);
            int size = LodTree.Size(coord.LodLevel), last = _light.Blocks() / size;
            return coord.Y >= first.Y && coord.Y <= first.Y + last + SkyLight.Range / size && Within(coord.X - first.X) && Within(coord.Z - first.Z);

            bool Within(int difference) => WorldWrap.ChunkDelta(difference, coord.LodLevel) is var delta && delta >= 0 && delta <= last;
        }

        private sealed class Job(Cube owner, ChunkCoord corner) : IJob
        {
            public void Execute(JobContext context)
            {
                owner._light.Compute(corner, context.Provider.GetChunkData, context.BlockRegistry);
                owner._finished = true;
            }

            public void Discard(JobContext? context) => owner._working = false;
        }

        public void Dispose()
        {
            _gpu.SharedTextures.Remove(_name);
            _texture.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var cube in _cubes) cube.Dispose();
    }
}
