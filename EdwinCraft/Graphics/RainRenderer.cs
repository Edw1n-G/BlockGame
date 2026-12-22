using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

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

    private static readonly DrawState State = DrawState.World with
    {
        Topology = PrimitiveTopology.LineList, Vertices = new(3 * sizeof(float), new VertexAttribute(0, Format.R32G32B32Sfloat, 0))
    };

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private readonly float[] _data = new float[(Rain.MaxDrops + Rain.MaxSplashes * SplashLines) * 6];

    public RainRenderer(Gpu gpu)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("rain.vert"), Shader.PathOf("rain.frag"));
    }

    /// <summary>Draws rain streaks in <paramref name="color"/>, snowflakes and splashes in <paramref name="snowColor"/>.</summary>
    public void Draw(Rain rain, CameraOrigin origin, Matrix4x4 view, Matrix4x4 projection, Vector3 color, Vector3 snowColor)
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
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        var vertices = _gpu.Upload<float>(_data.AsSpan(0, lines * 6));
        if (rainLines > 0)
        {
            _shader.SetUniform("uColor", color);
            _gpu.Draw(_shader, State, vertices, rainLines * 2);
        }
        if (lines > rainLines)
        {
            _shader.SetUniform("uColor", snowColor);
            _gpu.Draw(_shader, State, vertices, (lines - rainLines) * 2, first: rainLines * 2);
        }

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
    }
}
