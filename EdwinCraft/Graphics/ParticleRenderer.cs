using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Textures;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>Draws <see cref="BlockParticles"/> as textured point sprites. Main thread only.</summary>
public sealed class ParticleRenderer : IDisposable
{
    /// <summary>Edge length of a debris piece, in blocks.</summary>
    public const float PieceSize = 0.08f;
    /// <summary>Drops are mixed with this much white: small drops in the air look brighter than a body of water.</summary>
    public const float DropWhiteness = 0.55f;
    private const int FloatsPerParticle = 8;

    private static readonly DrawState State = DrawState.World with
    {
        Topology = PrimitiveTopology.PointList,
        Vertices = new(FloatsPerParticle * sizeof(float), new(0, Format.R32G32B32Sfloat, 0), new(1, Format.R32G32B32A32Sfloat, 12), new(2, Format.R32Sfloat, 28))
    };

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private readonly float[] _data = new float[BlockParticles.MaxParticles * FloatsPerParticle];

    public ParticleRenderer(Gpu gpu)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("particle.vert"), Shader.PathOf("particle.frag"));
    }

    /// <summary>Draws the particles relative to <paramref name="origin"/>; <paramref name="view"/> is camera-relative.</summary>
    public void Draw(BlockParticles particles, CameraOrigin origin, Matrix4x4 view, Matrix4x4 projection, TextureArray texture,
        float framebufferHeight, float daylight)
    {
        var active = particles.Active;
        if (active.IsEmpty) return;
        for (int i = 0; i < active.Length; i++)
        {
            ref readonly var p = ref active[i];
            int o = i * FloatsPerParticle;
            var position = origin.Relative(p.Position);
            _data[o] = position.X; _data[o + 1] = position.Y; _data[o + 2] = position.Z;
            _data[o + 3] = p.TextureOffset.X; _data[o + 4] = p.TextureOffset.Y; _data[o + 5] = p.Layer;
            _data[o + 6] = p.Wet ? DropWhiteness : 0;
            _data[o + 7] = 1 - p.Smaller;
        }
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        // projection.M22 = 1 / tan(fov / 2): pixels per block at unit distance is height * M22 / 2.
        _shader.SetUniform("uPointScale", framebufferHeight * projection.M22 * 0.5f * PieceSize);
        _shader.SetUniform("uDaylight", daylight);
        _shader.SetTexture("uTexture", texture.Texture);
        _gpu.Draw(_shader, State, _gpu.Upload<float>(_data.AsSpan(0, active.Length * FloatsPerParticle)), active.Length);
    }

    public void Dispose()
    {
        _shader.Dispose();
    }
}
