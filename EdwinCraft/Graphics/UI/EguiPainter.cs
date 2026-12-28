using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Graphics.Vulkan;
using Egui;
using Egui.Epaint;
using Egui.Silk.NET;
using Egui.Viewport;
using Silk.NET.Input;
using Silk.NET.Vulkan;
using Silk.NET.Windowing;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// Draws what Egui produces. The package collects the input and only knows how to draw with OpenGL, so this is its
/// drawing half for Vulkan: textures that Egui changes piece by piece, and triangles cut off at a rectangle each.
/// </summary>
public sealed class EguiPainter : SilkIntegration
{
    // Egui's vertex: position in points, texture coordinate, color multiplied by its alpha.
    private static readonly DrawState State = DrawState.Overlay with
    {
        Blend = Blend.Premultiplied,
        Vertices = new VertexLayout((uint)Marshal.SizeOf<Vertex>(), new(0, Format.R32G32Sfloat, 0), new(1, Format.R32G32Sfloat, 8), new(2, Format.R8G8B8A8Unorm, 16))
    };

    private readonly Gpu _gpu;
    private readonly Vulkan.Shader _shader;
    private readonly Dictionary<TextureId, GpuTexture> _textures = [];
    // What the last run made, to draw it again without asking Egui.
    private readonly List<(Rect Clip, Mesh Mesh)> _drawn = [];
    private readonly List<TextureId> _unused = [];
    private float _scale = 1;
    private readonly IWindow _window;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _focused = true;
    private readonly Action<string> _copy;

    /// <param name="copy">Puts a text on the clipboard; the package drops what Egui wants copied.</param>
    public EguiPainter(Gpu gpu, Context context, IWindow window, IInputContext input, Action<string> copy) : base(context, window, input)
    {
        _copy = copy;
        // Ctrl with plus or minus would change the size behind the back of GameSettings.UiSize.
        context.OptionsMut((ref Options options) => options.ZoomWithKeyboard = false);
        _gpu = gpu;
        _window = window;
        window.FocusChanged += OnFocus;
        _shader = new Vulkan.Shader(gpu, Vulkan.Shader.PathOf("ui.vert"), Vulkan.Shader.PathOf("ui.frag"));
    }

    /// <summary>The window's size in points of a UI of the normal size.</summary>
    public Vector2 WindowPoints => new Vector2(_window.Size.X, _window.Size.Y) / SystemScale;

    /// <summary>
    /// The package's own Run with a UI that is <paramref name="scale"/> times as large. Egui's zoom does not do for that,
    /// because the package would go on telling it the size of the window in points of the normal size.
    /// </summary>
    public void Run(Action<Ui> draw, float scale)
    {
        if (_window.Size.X <= 0 || _window.Size.Y <= 0) return; // Minimized.
        var points = WindowPoints / scale;
        _rawInput.ViewportId = ViewportId.Root;
        _rawInput.Focused = _focused;
        _rawInput.Time = _clock.Elapsed.TotalSeconds;
        _rawInput.ScreenRect = Rect.FromMinSize(new EPos2(0, 0), new EVec2(points.X, points.Y));
        _rawInput.Viewports = _rawInput.Viewports.SetItem(ViewportId.Root, new ViewportInfo
        {
            Title = _window.Title,
            Events = [],
            NativePixelsPerPoint = SystemScale * scale * _window.FramebufferSize.X / _window.Size.X,
            Focused = _focused,
            InnerRect = _rawInput.ScreenRect
        });
        DrawOutput(EguiContext.Run(_rawInput, draw));
        _rawInput = new RawInput();
    }

    // How large Windows shows things on this screen. The package divides places of the mouse by it.
    private float SystemScale => _window.Native?.Win32 is { } window ? GetDpiForWindow(window.Hwnd) / 96f : 1;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    private void OnFocus(bool focused) => _focused = focused;

    /// <summary>The text that Egui wants on the clipboard after a run; null when nothing was copied or cut.</summary>
    internal static string? CopiedText(in FullOutput output)
    {
        string? copied = null;
        foreach (var command in output.PlatformOutput.Commands)
            if (command.Inner is OutputCommand.CopyText { Value: { Length: > 0 } text }) copied = text;
        return copied;
    }

    protected override void DrawOutput(in FullOutput output)
    {
        if (CopiedText(output) is { } copied) _copy(copied);

        // Egui is done with these after the run before, but that may have been drawn until now.
        foreach (var id in _unused)
            if (_textures.Remove(id, out var texture)) texture.Dispose();
        _unused.Clear();
        _unused.AddRange(output.TexturesDelta.Free);
        foreach (var (id, changes) in output.TexturesDelta.Set)
            foreach (var change in changes)
                Update(id, change);

        _scale = output.PixelsPerPoint;
        _drawn.Clear();
        foreach (var clipped in EguiContext.Tessellate([.. output.Shapes], _scale))
            if (clipped.Primitive.Inner is Primitive.Mesh { Value: var mesh }) _drawn.Add((clipped.ClipRect, mesh));
        DrawAgain();
    }

    /// <summary>Draws what the last run made.</summary>
    public void DrawAgain()
    {
        var (width, height) = (_gpu.Target.Width, _gpu.Target.Height);
        _shader.SetUniform("uScreenSize", new Vector2(width, height) / _scale);
        foreach (var (clip, mesh) in _drawn)
        {
            int left = Pixel(clip.Min.X, 0, width), right = Pixel(clip.Max.X, left, width);
            int top = Pixel(clip.Min.Y, 0, height), bottom = Pixel(clip.Max.Y, top, height);
            if (left == right || top == bottom || mesh.Indices.Length == 0) continue;
            _gpu.SetClip(left, top, (uint)(right - left), (uint)(bottom - top));
            _shader.SetTexture("uTexture", _textures[mesh.TextureId]);
            _gpu.DrawIndexed(_shader, State, _gpu.Upload(mesh.Vertices.AsSpan()), _gpu.Upload(mesh.Indices.AsSpan()), mesh.Indices.Length);
        }
        _gpu.SetClip(0, 0, width, height);

        int Pixel(float point, int least, uint most) => Math.Clamp((int)MathF.Round(point * _scale), least, (int)most);
    }

    private void Update(TextureId id, ImageDelta change)
    {
        if (change.Image.Inner is not ImageData.Color { Value: var image }) return;
        var (width, height) = ((uint)image.Size[0], (uint)image.Size[1]);
        if (change.Pos is { } corner)
        {
            _textures[id].Write<Color32>([.. image.Pixels], area: ((int)corner[0], (int)corner[1], width, height));
        }
        else
        {
            if (_textures.Remove(id, out var old)) old.Dispose();
            var options = change.Options;
            _textures[id] = new GpuTexture(_gpu, Format.R8G8B8A8Unorm, width, height, new Sampling(ToVulkan(options.Magnification), ToVulkan(options.Minification),
                options.MipmapMode == TextureFilter.Linear ? SamplerMipmapMode.Linear : SamplerMipmapMode.Nearest, options.WrapMode switch
                {
                    TextureWrapMode.ClampToEdge => SamplerAddressMode.ClampToEdge,
                    TextureWrapMode.MirroredRepeat => SamplerAddressMode.MirroredRepeat,
                    _ => SamplerAddressMode.Repeat
                }), mips: options.MipmapMode != null ? GpuTexture.MipsFor(width, height) : 1);
            _textures[id].Write<Color32>([.. image.Pixels]);
        }
        _textures[id].GenerateMips();
    }

    private static Filter ToVulkan(TextureFilter filter) => filter == TextureFilter.Linear ? Filter.Linear : Filter.Nearest;

    public override void Dispose()
    {
        _window.FocusChanged -= OnFocus;
        foreach (var texture in _textures.Values) texture.Dispose();
        _textures.Clear();
        _shader.Dispose();
        base.Dispose();
    }
}
