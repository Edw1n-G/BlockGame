using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// PS1-style look: the world is drawn into a low-resolution picture (240 lines, like most PS1 games),
/// then scaled up with nearest sampling and reduced to 15-bit color with a 4x4 ordered dither.
/// The UI is drawn afterwards at full resolution so text stays readable. Main thread only.
/// </summary>
public sealed class RetroPostProcess : IDisposable
{
    /// <summary>Scene height in pixels; the width follows the window's aspect ratio.</summary>
    public const int SceneHeight = 240;

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private RenderTarget? _scene;

    public RetroPostProcess(Gpu gpu)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("screen.vert"), Shader.PathOf("retro.frag"));
    }

    /// <summary>Low-resolution scene size for a window: <see cref="SceneHeight"/> lines (never more than the window), same aspect.</summary>
    /// <summary>Terrain vertices snap to whole pixels of the low-resolution scene, like the PS1 without sub-pixel precision.</summary>
    public const float SnapPixels = 1f;

    /// <summary>The vertex snap grid (cells per half screen) for a scene size.</summary>
    public static System.Numerics.Vector2 SnapGrid((int Width, int Height) scene) =>
        new System.Numerics.Vector2(scene.Width, scene.Height) * 0.5f / SnapPixels;

    public static (int Width, int Height) SceneSize(int windowWidth, int windowHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0) return (1, 1);
        int height = Math.Min(SceneHeight, windowHeight);
        int width = Math.Max(1, (int)MathF.Round(windowWidth * (float)height / windowHeight));
        return (width, height);
    }

    /// <summary>Redirects drawing into the low-resolution scene; call before clearing the frame.</summary>
    public void Begin(int windowWidth, int windowHeight)
    {
        var (width, height) = SceneSize(windowWidth, windowHeight);
        if (_scene == null || (_scene.Width, _scene.Height) != ((uint)width, (uint)height))
        {
            _scene?.DisposeTextures();
            _scene = RenderTarget.Create(_gpu, (uint)width, (uint)height, Sampling.Nearest, format: HdrPostProcess.SceneFormat);
        }
        _gpu.SetTarget(_scene);
    }

    /// <summary>Draws the low-resolution scene over the whole screen, which drawing goes to again.</summary>
    public void End()
    {
        _gpu.SetTarget(_gpu.Screen);
        _shader.SetTexture("uScene", _scene!.Color);
        _shader.SetUniform("uSceneSize", new System.Numerics.Vector2(_scene.Width, _scene.Height));
        _gpu.Draw(_shader, DrawState.Overlay, 3);
    }

    public void Dispose()
    {
        _scene?.DisposeTextures();
        _shader.Dispose();
    }
}
