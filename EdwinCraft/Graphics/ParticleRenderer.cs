using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Textures;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws <see cref="BlockParticles"/> as textured point sprites. Main thread only.</summary>
public sealed class ParticleRenderer : IDisposable
{
    /// <summary>Edge length of a debris piece, in blocks.</summary>
    public const float PieceSize = 0.08f;
    /// <summary>Drops are mixed with this much white: small drops in the air look brighter than a body of water.</summary>
    public const float DropWhiteness = 0.55f;
    private const int FloatsPerParticle = 8;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao, _vbo;
    private readonly float[] _data = new float[BlockParticles.MaxParticles * FloatsPerParticle];

    public unsafe ParticleRenderer(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "particle.vert"), Path.Combine(dir, "particle.frag"));
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_data.Length * sizeof(float)), null, BufferUsageARB.StreamDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, FloatsPerParticle * sizeof(float), (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, FloatsPerParticle * sizeof(float), (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 1, VertexAttribPointerType.Float, false, FloatsPerParticle * sizeof(float), (void*)(7 * sizeof(float)));
        gl.BindVertexArray(0);
    }

    /// <summary>Draws the particles relative to <paramref name="origin"/>; <paramref name="view"/> is camera-relative.</summary>
    public unsafe void Draw(BlockParticles particles, CameraOrigin origin, Matrix4x4 view, Matrix4x4 projection, TextureArray texture,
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
        _gl.Enable(EnableCap.ProgramPointSize);
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        // projection.M22 = 1 / tan(fov / 2): pixels per block at unit distance is height * M22 / 2.
        _shader.SetUniform("uPointScale", framebufferHeight * projection.M22 * 0.5f * PieceSize);
        _shader.SetUniform("uTexture", 0);
        _shader.SetUniform("uDaylight", daylight);
        texture.Bind(TextureUnit.Texture0);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* data = _data)
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(active.Length * FloatsPerParticle * sizeof(float)), data);
        _gl.DrawArrays(PrimitiveType.Points, 0, (uint)active.Length);
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
