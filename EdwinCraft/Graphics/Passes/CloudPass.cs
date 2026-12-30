using System.Numerics;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>
/// The clouds and the distant rain of a planet (<see cref="PlanetWeather"/>). Clouds are thin flat layers one above the
/// other; rain, and storm clouds as seen from the side, hang on cylinders around the viewer. Mountains cut all of them
/// through the depth test, without a picture of the depth. Both read the weather from one small map, which is painted anew as the fronts move.
/// </summary>
/// <param name="seconds">The weather clock.</param>
/// <param name="viewEnd">How far terrain is drawn, in blocks.</param>
public sealed class CloudPass : IRenderPass
{
    // The layers lie closer where most clouds are.
    private static readonly float[] Heights = [0, 4, 9, 15, 22, 30, 38, 46, 54, 62, 70, 78, 86, 94, 102, 110];
    private static readonly float[] Radii = [5600, 4500, 3650, 2950, 2400, 1950, 1580, 1280, 1040, 840, 680, 550, 440, 340];
    private const int NoiseSize = 256, CylinderSides = 48;
    private const double RepaintSeconds = 0.5;
    /// <summary>For so long the clouds of one copy are carried along before they start again; see clouds.glsl.</summary>
    private const double CarriedSeconds = 240;

    private static readonly DrawState State = DrawState.TwoSided with { Blend = Blend.Alpha, DepthWrite = false };

    private readonly Gpu _gpu;
    private readonly Shader _clouds, _rain;
    private readonly GpuTexture _map, _ground, _noise;
    private readonly PlanetWeather _weather;
    private readonly Func<double> _seconds;
    private readonly Func<float> _viewEnd;
    private readonly uint[] _painted = new uint[PlanetWeather.MapSize * PlanetWeather.MapSize];
    private readonly float[] _layers = new float[Heights.Length], _thickness = new float[Heights.Length];
    private double _paintedAt = double.NaN;

    public CloudPass(Gpu gpu, PlanetWeather weather, Func<double> seconds, Func<float> viewEnd)
    {
        (_gpu, _weather, _seconds, _viewEnd) = (gpu, weather, seconds, viewEnd);
        _clouds = new Shader(gpu, Shader.PathOf("cloud.vert"), Shader.PathOf("cloud.frag"));
        _rain = new Shader(gpu, Shader.PathOf("rain_far.vert"), Shader.PathOf("rain_far.frag"));
        var around = Sampling.Linear with { Wrap = SamplerAddressMode.Repeat };
        _map = new(gpu, Format.R8G8B8A8Unorm, PlanetWeather.MapSize, PlanetWeather.MapSize, around);
        _ground = new(gpu, Format.R8Unorm, PlanetWeather.MapSize, PlanetWeather.MapSize, around);
        var ground = new byte[PlanetWeather.MapSize * PlanetWeather.MapSize];
        weather.PaintGround(ground);
        _ground.Write<byte>(ground);
        _noise = new(gpu, Format.R8Unorm, NoiseSize, NoiseSize, around with { Mips = SamplerMipmapMode.Linear }, GpuTexture.MipsFor(NoiseSize, NoiseSize));
        _noise.Write<byte>(Puffs());
        _noise.GenerateMips();
    }

    public int Order => PassOrder.Clouds;
    public bool Shown { get; set; }

    // Noise in which every value is equally frequent, so that a cover of one half really hides half of the sky.
    private static byte[] Puffs()
    {
        var values = new float[NoiseSize * NoiseSize];
        for (int i = 0; i < values.Length; i++)
            values[i] = PlanetNoise.Fractal(i % NoiseSize / (float)NoiseSize, i / NoiseSize / (float)NoiseSize, 5, 5, 77, 0.55f);
        var order = Enumerable.Range(0, values.Length).ToArray();
        Array.Sort(values, order);
        var puffs = new byte[values.Length];
        for (int rank = 0; rank < order.Length; rank++) puffs[order[rank]] = (byte)(rank * 256L / order.Length);
        return puffs;
    }

    public void Draw(in FrameContext frame)
    {
        if (!Shown || frame.CameraInWater) return;
        double now = _seconds();
        // Not "later than": a server can set the clock back.
        if (!(Math.Abs(now - _paintedAt) < RepaintSeconds))
        {
            _weather.Paint(now, _painted);
            _map.Write<uint>(_painted);
            _paintedAt = now;
        }
        // What is farther away comes first.
        bool below = frame.ViewerPosition.Y < PlanetWeather.CloudBase;
        if (below) DrawClouds(frame, now);
        DrawRain(frame, now);
        if (!below) DrawClouds(frame, now);
    }

    private void DrawClouds(in FrameContext frame, double now)
    {
        // From the lowest up to the viewer, then from the highest down.
        float eye = frame.ViewerPosition.Y - PlanetWeather.CloudBase;
        int at = 0;
        for (int i = 0; i < Heights.Length && Heights[i] < eye; i++) Add(i);
        for (int i = Heights.Length - 1; i >= 0 && Heights[i] >= eye; i--) Add(i);
        void Add(int i)
        {
            _layers[at] = Heights[i];
            _thickness[at++] = i == 0 ? Heights[1] : Heights[i] - Heights[i - 1];
        }

        Share(_clouds, frame, now);
        _clouds.SetUniform("uBase", PlanetWeather.CloudBase);
        _clouds.SetUniform("uLayers", _layers);
        _clouds.SetUniform("uThickness", _thickness);
        _gpu.Draw(_clouds, State, Heights.Length * 6);
    }

    private void DrawRain(in FrameContext frame, double now)
    {
        Share(_rain, frame, now);
        _rain.SetUniform("uBase", PlanetWeather.CloudBase);
        _rain.SetUniform("uTop", PlanetWeather.CloudTop);
        _rain.SetTexture("uGround", _ground);
        _rain.SetUniform("uRadii", Radii);
        _rain.SetUniform("uSides", CylinderSides);
        _rain.SetUniform("uFall", (float)(now * 0.05 % 1));
        _gpu.Draw(_rain, State, Radii.Length * CylinderSides * 6);
    }

    private void Share(Shader shader, in FrameContext frame, double now)
    {
        shader.SetUniform("uView", frame.View);
        shader.SetUniform("uProjection", frame.Projection);
        shader.SetUniform("uCamera", frame.ViewerPosition);
        shader.SetTexture("uWeather", _map);
        shader.SetUniform("uPeriod", _weather.Period);
        shader.SetTexture("uNoise", _noise);
        shader.SetUniform("uCarriedSeconds", (float)CarriedSeconds);
        shader.SetUniform("uPhase", (float)(now / CarriedSeconds % 1));
        shader.SetUniform("uSunDirection", frame.Light.SunDirection);
        shader.SetUniform("uReach", _viewEnd());
        shader.SetUniform("uFogColor", frame.FogColor);
        shader.SetUniform("uFogStart", frame.FogStart);
        shader.SetUniform("uFogEnd", frame.FogEnd);
        shader.SetUniform("uDaylight", frame.Daylight);
    }

    public void Dispose()
    {
        _clouds.Dispose();
        _rain.Dispose();
        _map.Dispose();
        _ground.Dispose();
        _noise.Dispose();
    }
}
