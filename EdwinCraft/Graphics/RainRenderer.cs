using System.Numerics;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws <see cref="Rain"/> drops as short vertical line segments. Main thread only.</summary>
public sealed class RainRenderer : IDisposable
{
    /// <summary>Visible streak length in blocks.</summary>
    public const float StreakLength = 0.7f;
    /// <summary>Snowflakes are drawn as short white segments of this length.</summary>
    public const float FlakeLength = 0.12f;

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

    /// <summary>Draws rain streaks in <paramref name="color"/> and snowflakes (above the snow line) in <paramref name="snowColor"/>.</summary>
    public unsafe void Draw(Rain rain, CameraOrigin origin, Matrix4x4 view, Matrix4x4 projection, Vector3 color, Vector3 snowColor)
    {
        var drops = rain.Drops;
        if (drops.IsEmpty) return;
        // Rain first, snow from the back of the buffer, so each is one draw call.
        int rainCount = 0, snowCount = 0;
        for (int i = 0; i < drops.Length; i++)
        {
            bool snow = Rain.IsSnow(drops[i]);
            var d = origin.Relative(drops[i]);
            int o = snow ? (drops.Length - 1 - snowCount++) * 6 : rainCount++ * 6;
            _data[o] = d.X; _data[o + 1] = d.Y; _data[o + 2] = d.Z;
            _data[o + 3] = d.X; _data[o + 4] = d.Y + (snow ? FlakeLength : StreakLength); _data[o + 5] = d.Z;
        }
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* data = _data)
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(drops.Length * 6 * sizeof(float)), data);
        if (rainCount > 0)
        {
            _shader.SetUniform("uColor", color);
            _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)(rainCount * 2));
        }
        if (snowCount > 0)
        {
            _shader.SetUniform("uColor", snowColor);
            _gl.DrawArrays(PrimitiveType.Lines, rainCount * 2, (uint)(snowCount * 2));
        }
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
