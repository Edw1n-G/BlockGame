using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>What casts a shadow; must match sun_shadow.glsl.</summary>
[Flags]
public enum ShadowKind : byte { World = 1, Characters = 2, FarPlants = 4, Models = 8 }

/// <summary>A render pass whose things cast shadows; the renderer asks each frame before anything is drawn.</summary>
public interface IShadowCaster
{
    /// <summary>Adds what can cast a shadow, also what is behind the camera.</summary>
    void CastShadows(SunShadows shadows);
}

/// <summary>
/// Shadows of the sun, on cards that can trace rays: each lit pixel sends one ray towards the sun
/// (<c>sun_shadow.glsl</c>). This class keeps what the rays can meet: the terrain at the detail it is drawn with and, new
/// every frame, what the <see cref="IShadowCaster"/>s add. Graphics thread only.
/// </summary>
public sealed class SunShadows : IDisposable
{
    private readonly Gpu _gpu;
    private readonly RayScene _scene;
    private readonly ChunkRayShapes _chunks;
    private readonly ModelShadows _models;
    // The scene is laid out around a place that stays while the player moves, so the terrain in it need not be moved.
    private CameraOrigin? _anchor;
    private const float AnchorDistance = 128;
    private Vector3 _player;
    private SceneLight? _light;
    /// <summary>Seconds the shadows take to appear, all together, once everything that casts one is there.</summary>
    private const float FadeSeconds = 0.5f;
    private float _shown; // 0 to 1
    private long _lastUpdate;
    /// <summary>How far around the player shadows are seen, in blocks.</summary>
    public float Reach { get; private set; }

    internal SunShadows(Gpu gpu, ChunkMeshFactory meshes, Core.Blocks.Models.BlockModels models)
    {
        _gpu = gpu;
        _scene = gpu.Rays ?? throw new NotSupportedException("The graphics card cannot trace rays.");
        _chunks = new(gpu, meshes);
        _models = new(gpu, models);
    }

    /// <summary>Prepares the frame's shadows and fills in the sun's part of <paramref name="light"/>.</summary>
    /// <param name="culler">Knows which far chunks are drawn and which meshes changed.</param>
    /// <param name="player">Shadows reach <paramref name="radius"/> blocks around here; 0 switches them off.</param>
    /// <param name="origin">The viewing camera: rays start relative to it.</param>
    internal void Update(ChunkProvider provider, LodCuller culler, Vector3 player, float radius, in CameraOrigin origin,
        IEnumerable<IShadowCaster> casters, SceneLight light, float time, float rain)
    {
        using (_gpu.Measure("Compact shapes")) _scene.Compact();
        culler.WantsDrawn = radius > 0;
        light.SunShadow = 0;
        float seconds = (float)Stopwatch.GetElapsedTime(_lastUpdate).TotalSeconds;
        _lastUpdate = Stopwatch.GetTimestamp();
        if (radius <= 0)
        {
            _chunks.Clear();
            _models.Clear();
            _shown = 0;
            return;
        }
        (_player, _light, Reach) = (player, light, radius);
        if (_anchor is not { } anchor || Vector3.Distance(anchor.Position, player) > AnchorDistance) _anchor = anchor = CameraOrigin.From(player);
        using (_gpu.Measure("Shapes of chunks")) _chunks.Update(provider, culler, player, anchor);
        using (_gpu.Measure("Shapes of models")) _models.Update(provider, culler, player, anchor);
        light.FarPlantShadows = float.MaxValue;
        if (_chunks.Complete) _shown = Math.Min(_shown + seconds / FadeSeconds, 1);
        light.SunShadow = SceneLight.ShadeAt(time, rain) * _shown;
        if (light.SunShadow <= 0) return; // At night the chunks are kept for the morning.
        light.ShadowCenter = origin.Relative(player);
        light.ShadowOrigin = -origin.Relative(anchor.Position);
        light.ShadowRadius = radius;
        using (_gpu.Measure("Shapes of things")) foreach (var caster in casters) caster.CastShadows(this);
        _models.Cast();
        using (_gpu.Measure("Build scene")) _scene.Build();
    }

    /// <summary>Lets the ground take the shadows of <see cref="ShadowKind.FarPlants"/> from this many blocks away from the player.</summary>
    public void StartFarPlants(float distance) => _light!.FarPlantShadows = distance;

    /// <summary>Adds a thing that casts a shadow in this frame.</summary>
    /// <param name="turn">The thing's own scale and rotation.</param>
    /// <param name="position">Where its origin is in the world.</param>
    public void Add(RayShape shape, in Matrix4x4 turn, Vector3 position, ShadowKind kind) =>
        _scene.Add(shape, turn * Matrix4x4.CreateTranslation(_anchor!.Value.Relative(WorldWrap.NearestImage(position, _player))), (byte)kind);

    public void Dispose()
    {
        _chunks.Dispose();
        _models.Dispose();
    }
}
