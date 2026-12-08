using System.Numerics;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws <see cref="Rain"/> drops as short vertical line segments. Main thread only.</summary>
public sealed class RainRenderer : IDisposable
{
    /// <summary>Visible streak length in blocks.</summary>
    public const float StreakLength = 0.7f;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao, _vbo;
    private readonly float[] _data = new float[Rain.MaxDrops * 6];

    public unsafe RainRenderer(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "rain.vert"), Path.Combine(dir, "rain.frag"));
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_data.Length * sizeof(float)), null, BufferUsageARB.StreamDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), (void*)0);
        gl.BindVertexArray(0);
    }

    public unsafe void Draw(Rain rain, Matrix4x4 view, Matrix4x4 projection, Vector3 color)
    {
        var drops = rain.Drops;
        if (drops.IsEmpty) return;
        for (int i = 0; i < drops.Length; i++)
        {
            var d = drops[i];
            int o = i * 6;
            _data[o] = d.X; _data[o + 1] = d.Y; _data[o + 2] = d.Z;
            _data[o + 3] = d.X; _data[o + 4] = d.Y + StreakLength; _data[o + 5] = d.Z;
        }
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uColor", color);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* data = _data)
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(drops.Length * 6 * sizeof(float)), data);
        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)(drops.Length * 2));
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
