using System.Numerics;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws <see cref="Fireflies"/> as glowing point sprites, blended additively. Main thread only.</summary>
public sealed class FireflyRenderer : IDisposable
{
    /// <summary>Diameter of a fly's glow, in blocks.</summary>
    public const float GlowSize = 0.5f;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao, _vbo;
    private readonly float[] _data = new float[Fireflies.MaxFlies * 4];

    public unsafe FireflyRenderer(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "firefly.vert"), Path.Combine(dir, "firefly.frag"));
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_data.Length * sizeof(float)), null, BufferUsageARB.StreamDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 4, VertexAttribPointerType.Float, false, 4 * sizeof(float), (void*)0);
        gl.BindVertexArray(0);
    }

    public unsafe void Draw(Fireflies fireflies, CameraOrigin origin, Matrix4x4 view, Matrix4x4 projection, float framebufferHeight)
    {
        var flies = fireflies.Flies;
        if (flies.IsEmpty) return;
        for (int i = 0; i < flies.Length; i++)
        {
            var position = origin.Relative(flies[i].Position);
            _data[i * 4] = position.X; _data[i * 4 + 1] = position.Y;
            _data[i * 4 + 2] = position.Z; _data[i * 4 + 3] = flies[i].Glow;
        }
        _gl.Enable(EnableCap.ProgramPointSize);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.One, BlendingFactor.One);
        _gl.DepthMask(false);
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uPointScale", framebufferHeight * projection.M22 * 0.5f * GlowSize);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* data = _data)
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(flies.Length * 4 * sizeof(float)), data);
        _gl.DrawArrays(PrimitiveType.Points, 0, (uint)flies.Length);
        _gl.BindVertexArray(0);
        _gl.DepthMask(true);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
