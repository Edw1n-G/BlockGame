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
public enum ShadowKind : byte { World = 1, Characters = 2 }

/// <summary>A render pass whose things cast shadows; the renderer asks each frame before anything is drawn.</summary>
public interface IShadowCaster
{
    /// <summary>Adds what can cast a shadow near the player, also what is behind the camera.</summary>
    void CastShadows(SunShadows shadows);
}

/// <summary>
/// Shadows of the sun near the player, on cards that can trace rays: each lit pixel sends one ray towards the sun
/// (<c>sun_shadow.glsl</c>). This class keeps what the rays can meet: the chunks around the player and, new every frame,
/// what the <see cref="IShadowCaster"/>s add. Farther away the light is as it is without shadows. Graphics thread only.
/// </summary>
public sealed class SunShadows : IDisposable
{
    private readonly RayScene _scene;
    private readonly ChunkRayShapes _chunks;
    private CameraOrigin _origin;
    private Vector3 _player;
    private float _radius;

    internal SunShadows(Gpu gpu, ChunkMeshFactory meshes, BlockRegistry blocks)
    {
        _scene = gpu.Rays ?? throw new NotSupportedException("The graphics card cannot trace rays.");
        _chunks = new(gpu, meshes, blocks);
    }

    /// <summary>Prepares the frame's shadows and fills in the sun's part of <paramref name="light"/>.</summary>
    /// <param name="changed">Chunks whose mesh changed since the last call.</param>
    /// <param name="player">Shadows reach <paramref name="radius"/> blocks around here; 0 switches them off.</param>
    /// <param name="origin">The viewing camera: rays start relative to it.</param>
    internal void Update(ChunkProvider provider, IReadOnlyList<ChunkCoord> changed, Vector3 player, float radius, in CameraOrigin origin,
        IEnumerable<IShadowCaster> casters, SceneLight light, float time, float rain)
    {
        light.SunShadow = radius > 0 ? SceneLight.ShadeAt(time, rain) : 0;
        if (radius <= 0)
        {
            _chunks.Clear();
            return;
        }
        (_origin, _player, _radius) = (origin, player, radius);
        _chunks.Update(provider, changed, ChunkOf(player), radius);
        if (light.SunShadow <= 0) return; // At night the chunks are kept for the morning.
        light.SunDirection = DayCycle.SunDirection(time);
        light.ShadowCenter = origin.Relative(player);
        light.ShadowRadius = radius;
        foreach (var (coord, shape) in _chunks.Shapes)
            _scene.Add(shape, Matrix4x4.CreateTranslation(origin.Relative(ChunkRayShapes.CornerOf(coord, player))), (byte)ShadowKind.World);
        foreach (var caster in casters) caster.CastShadows(this);
        _scene.Build();
    }

    private static ChunkCoord ChunkOf(Vector3 position)
    {
        var chunk = position / ChunkData.ChunkSize;
        return new((int)MathF.Floor(chunk.X), (int)MathF.Floor(chunk.Y), (int)MathF.Floor(chunk.Z), 0);
    }

    /// <summary>Whether something within <paramref name="reach"/> of a world position can cast a shadow that is seen.</summary>
    public bool Reaches(Vector3 position, float reach) => Vector3.Distance(WorldWrap.NearestImage(position, _player), _player) - reach < _radius;

    /// <summary>Adds a thing that casts a shadow in this frame.</summary>
    /// <param name="turn">The thing's own scale and rotation.</param>
    /// <param name="position">Where its origin is in the world.</param>
    public void Add(RayShape shape, in Matrix4x4 turn, Vector3 position, ShadowKind kind) =>
        _scene.Add(shape, turn * Matrix4x4.CreateTranslation(_origin.Relative(WorldWrap.NearestImage(position, _player))), (byte)kind);

    public void Dispose() => _chunks.Dispose();
}
