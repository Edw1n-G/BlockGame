using System.Numerics;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// The world is drawn into a picture that can hold more light than a screen shows. This makes the picture for the
/// screen from it: what is brighter than white (lava, lamps, the sun) glows into its surroundings and then everything is
/// brought into the range of the screen. The UI is drawn afterwards. Main thread only.
/// </summary>
public sealed class HdrPostProcess : IDisposable
{
    /// <summary>Holds linear light of any strength.</summary>
    public const Format SceneFormat = Format.R16G16B16A16Sfloat;
    // The smallest picture is 1/64 of the screen, so the glow reaches about a tenth of the screen's height.
    private const int GlowSizes = 6;
    private const float GlowStrength = 0.07f;

    private readonly Gpu _gpu;
    private readonly Shader _show, _glow;
    private RenderTarget? _scene;
    private readonly List<RenderTarget> _glows = [];

    public HdrPostProcess(Gpu gpu)
    {
        _gpu = gpu;
        _show = new Shader(gpu, Shader.PathOf("screen.vert"), Shader.PathOf("show.frag"));
        _glow = new Shader(gpu, Shader.PathOf("screen.vert"), Shader.PathOf("glow.frag"));
    }

    /// <summary>Turns a color as a screen shows it into linear light, as <c>toLinear</c> in hdr.glsl.</summary>
    public static Vector3 ToLinear(Vector3 shown)
    {
        return new(One(shown.X), One(shown.Y), One(shown.Z));
        static float One(float c) => c <= 0.04045f ? Math.Max(c, 0) / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    /// <summary>Size of the picture of the world on a screen, in percent of each side.</summary>
    internal static (uint Width, uint Height) SceneSize(uint width, uint height, int percent) =>
        percent >= 100 ? (width, height) : (Math.Max(1, width * (uint)percent / 100), Math.Max(1, height * (uint)percent / 100));

    /// <summary>Lets drawing go into the picture of the world; call before clearing the frame.</summary>
    /// <param name="percent">How wide and high it is compared to the screen, at most 100.</param>
    public void Begin(int percent = 100)
    {
        var (width, height) = SceneSize(_gpu.Screen.Width, _gpu.Screen.Height, percent);
        uint samples = _gpu.UsableSamples(_gpu.Samples);
        if (_scene == null || (_scene.Width, _scene.Height, _scene.Samples) != (width, height, samples))
        {
            DisposeTextures();
            _scene = RenderTarget.Create(_gpu, width, height, Sampling.Linear, samples, SceneFormat);
        }
        _gpu.SetTarget(_scene);
    }

    /// <summary>Shows the picture on the whole screen, which drawing goes to again.</summary>
    public void End(bool glow)
    {
        using var part = _gpu.Measure("Post-processing");
        if (glow) DrawGlow();
        using var show = _gpu.Measure("Show on screen");
        _gpu.SetTarget(_gpu.Screen);
        _show.SetTexture("uScene", _scene!.Color);
        _show.SetTexture("uGlow", glow ? _glows[0].Color : _scene.Color);
        _show.SetUniform("uScaled", (_scene.Width, _scene.Height) != (_gpu.Screen.Width, _gpu.Screen.Height) ? 1 : 0);
        _show.SetUniform("uGlowStrength", glow ? GlowStrength : 0);
        _gpu.Draw(_show, DrawState.Overlay, 3);
    }

    private void DrawGlow()
    {
        using var part = _gpu.Measure("Glow");
        for (int i = _glows.Count; i < GlowSizes; i++)
            _glows.Add(new RenderTarget(new GpuTexture(_gpu, SceneFormat, Math.Max(1, _scene!.Width >> (i + 1)), Math.Max(1, _scene.Height >> (i + 1)),
                Sampling.Linear, usage: ImageUsageFlags.ColorAttachmentBit), null));
        Step(0, _scene!, _glows[0]);
        for (int i = 1; i < GlowSizes; i++) Step(1, _glows[i - 1], _glows[i]);
        for (int i = GlowSizes - 1; i > 0; i--) Step(2, _glows[i], _glows[i - 1]);
    }

    private void Step(int step, RenderTarget from, RenderTarget to)
    {
        _gpu.SetTarget(to);
        _glow.SetTexture("uSource", from.Color);
        _glow.SetUniform("uTexel", new Vector2(1f / from.Width, 1f / from.Height));
        _glow.SetUniform("uStep", step);
        _gpu.Draw(_glow, step == 2 ? DrawState.Overlay with { Blend = Blend.Add } : DrawState.Overlay, 3);
    }

    private void DisposeTextures()
    {
        _scene?.DisposeTextures();
        _scene = null;
        foreach (var glow in _glows) glow.DisposeTextures();
        _glows.Clear();
    }

    public void Dispose()
    {
        DisposeTextures();
        _show.Dispose();
        _glow.Dispose();
    }
}
