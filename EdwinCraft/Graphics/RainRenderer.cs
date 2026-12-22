using System.Numerics;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws <see cref="Rain"/> drops as short vertical line segments and splashes as three spraying ones. Main thread only.</summary>
public sealed class RainRenderer : IDisposable
{
    /// <summary>Visible streak length in blocks.</summary>
    public const float StreakLength = 0.7f;
    /// <summary>Snowflakes are drawn as short white segments of this length.</summary>
    public const float FlakeLength = 0.12f;

    /// <summary>How far a splash sprays in its lifetime, in blocks.</summary>
    public const float SplashSize = 0.18f;
    private const int SplashLines = 3;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao, _vbo;
    private readonly float[] _data = new float[(Rain.MaxDrops + Rain.MaxSplashes * SplashLines) * 6];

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

    /// <summary>Draws rain streaks in <paramref name="color"/>, snowflakes and splashes in <paramref name="snowColor"/>.</summary>
    public unsafe void Draw(Rain rain, CameraOrigin origin, Matrix4x4 view, Matrix4x4 projection, Vector3 color, Vector3 snowColor)
    {
        // Rain first, then what is bright (splashes and snow), so each colour is one draw call.
        int lines = 0;
        foreach (var drop in rain.Drops)
            if (!drop.Snow) Line(origin.Relative(drop.Position), new Vector3(0, StreakLength, 0));
        int rainLines = lines;
        foreach (var splash in rain.Splashes) Spray(origin.Relative(splash.Position), splash);
        foreach (var drop in rain.Drops)
            if (drop.Snow) Line(origin.Relative(drop.Position), new Vector3(0, FlakeLength, 0));
        if (lines == 0) return;
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* data = _data)
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(lines * 6 * sizeof(float)), data);
        if (rainLines > 0)
        {
            _shader.SetUniform("uColor", color);
            _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)(rainLines * 2));
        }
        if (lines > rainLines)
        {
            _shader.SetUniform("uColor", snowColor);
            _gl.DrawArrays(PrimitiveType.Lines, rainLines * 2, (uint)((lines - rainLines) * 2));
        }
        _gl.BindVertexArray(0);

        void Line(Vector3 from, Vector3 along)
        {
            var to = from + along;
            int o = lines++ * 6;
            _data[o] = from.X; _data[o + 1] = from.Y; _data[o + 2] = from.Z;
            _data[o + 3] = to.X; _data[o + 4] = to.Y; _data[o + 5] = to.Z;
        }

        // Droplets fly outwards from the point of impact. The place turns them, so splashes do not all look alike.
        void Spray(Vector3 centre, Rain.Splash splash)
        {
            float reach = SplashSize * splash.Age / Rain.SplashSeconds;
            float turn = (splash.Position.X + splash.Position.Z) * 40;
            for (int i = 0; i < SplashLines; i++)
            {
                var (sin, cos) = MathF.SinCos(turn + i * MathF.Tau / SplashLines);
                var direction = new Vector3(sin, 0.9f, cos);
                Line(centre + direction * reach, direction * 0.07f);
            }
        }
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
