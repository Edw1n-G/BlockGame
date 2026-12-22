using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>Draws <see cref="Fireflies"/> as glowing point sprites, blended additively. Main thread only.</summary>
public sealed class FireflyRenderer : IDisposable
{
    /// <summary>Diameter of a fly's glow, in blocks.</summary>
    public const float GlowSize = 0.5f;

    private static readonly DrawState State = DrawState.World with
    {
        Blend = Blend.Add, DepthWrite = false, Topology = PrimitiveTopology.PointList,
        Vertices = new(4 * sizeof(float), new VertexAttribute(0, Format.R32G32B32A32Sfloat, 0))
    };

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private readonly float[] _data = new float[Fireflies.MaxFlies * 4];

    public FireflyRenderer(Gpu gpu)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("firefly.vert"), Shader.PathOf("firefly.frag"));
    }

    public void Draw(Fireflies fireflies, CameraOrigin origin, Matrix4x4 view, Matrix4x4 projection, float framebufferHeight)
    {
        var flies = fireflies.Flies;
        if (flies.IsEmpty) return;
        for (int i = 0; i < flies.Length; i++)
        {
            var position = origin.Relative(flies[i].Position);
            _data[i * 4] = position.X; _data[i * 4 + 1] = position.Y;
            _data[i * 4 + 2] = position.Z; _data[i * 4 + 3] = flies[i].Glow;
        }
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uPointScale", framebufferHeight * projection.M22 * 0.5f * GlowSize);
        _gpu.Draw(_shader, State, _gpu.Upload<float>(_data.AsSpan(0, flies.Length * 4)), flies.Length);
    }

    public void Dispose()
    {
        _shader.Dispose();
    }
}
