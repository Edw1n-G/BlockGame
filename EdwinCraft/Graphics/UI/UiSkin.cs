using System.Collections.Immutable;
using EdwinCraft.Core.Content;
using Egui;
using Egui.Epaint;
using StbImageSharp;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// The pictures of the look (<see cref="UiLook.Pictures"/>) and what is drawn with them: framed windows, slots, the bar
/// behind a chosen line, the title picture and the film grain. The pictures keep their pixels, <see cref="UiLook.Pixel"/>
/// points each.
/// </summary>
internal static class UiSkin
{
    private const double GrainPerSecond = 14;
    private static readonly Rect Whole = Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1));

    private readonly record struct Picture(TextureHandle Handle, TextureId Id, int Width, int Height);

    // Egui frees a texture when its handle is collected. Only one context is in use at a time.
    private static readonly Dictionary<string, Picture> Loaded = [];

    /// <summary>Loads the pictures into a new context.</summary>
    public static void Load(Context ctx)
    {
        Loaded.Clear();
        foreach (string name in UiLook.Pictures)
        {
            var image = ImageResult.FromMemory(File.ReadAllBytes(UiLook.PictureOf(ContentFolders.Of(), name)), ColorComponents.RedGreenBlueAlpha);
            var pixels = new Color32[image.Width * image.Height];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = Color32.FromRgbaUnmultiplied(image.Data[i * 4], image.Data[i * 4 + 1], image.Data[i * 4 + 2], image.Data[i * 4 + 3]);
            // Soft where a small picture stands for a gradient over the whole screen.
            var options = name == "vignette" ? TextureOptions.Linear : name is "surface" or "grain" ? TextureOptions.NearestRepeat : TextureOptions.Nearest;
            var handle = ctx.LoadTexture($"look-{name}", new ImageData.Color(new ColorImage(new((nuint)image.Width, (nuint)image.Height), [.. pixels])), options);
            Loaded[name] = new Picture(handle, Egui.Load.SizedTexture.FromHandle(handle).Id, image.Width, image.Height);
        }
    }

    /// <summary>A window with the worn surface and the iron frame.</summary>
    public static SkinFrame Window(float margin = 14) => new(margin);

    /// <summary>The surface of a window over the whole screen.</summary>
    public static void PaintPage(Painter painter, Rect screen)
    {
        painter.RectFilled(screen, CornerRadius.Same(0), Color32.Black);
        painter.Add(Tiled("surface", screen, Color32.White));
        PaintVignette(painter, screen);
    }

    /// <summary>The title picture, large enough to cover the screen, in the middle of it.</summary>
    public static void PaintTitle(Painter painter, Rect screen)
    {
        var picture = Loaded["title"];
        float scale = MathF.Max(screen.Width / picture.Width, screen.Height / picture.Height);
        float width = screen.Width / (picture.Width * scale), height = screen.Height / (picture.Height * scale);
        painter.Image(picture.Id, screen, Rect.FromMinSize(new EPos2((1 - width) / 2, (1 - height) / 2), new EVec2(width, height)), Color32.White);
    }

    public static void PaintVignette(Painter painter, Rect screen) =>
        painter.Image(Loaded["vignette"].Id, screen, Whole, UiTheme.Faded(Color32.White, UiTheme.Look.Vignette));

    /// <summary>Film grain over everything, which jumps a few times per second.</summary>
    public static void PaintGrain(Context ctx)
    {
        float strength = UiTheme.Look.Grain;
        if (strength <= 0) return;
        long step = (long)(Environment.TickCount64 / 1000.0 * GrainPerSecond);
        // Any two numbers that do not repeat soon.
        var offset = new EVec2(step * 0.618034f % 1, step * 0.754878f % 1);
        ctx.LayerPainter(new LayerId(Order.Debug, new Id("film-grain"))).Add(Tiled("grain", ctx.ContentRect, UiTheme.Faded(Color32.White, strength), offset));
    }

    public static void PaintSlot(Painter painter, Rect rect, bool selected, bool hovered = false)
    {
        painter.Image(Loaded[selected ? "slot_selected" : "slot"].Id, rect, Whole, Color32.White);
        if (hovered && !selected) painter.Rect(rect, CornerRadius.Same(0), Color32.FromWhiteAlpha(10), new Stroke(1, UiTheme.WeakText), StrokeKind.Inside);
    }

    /// <summary>The bar behind the chosen line of a menu.</summary>
    public static void PaintHighlight(Painter painter, Rect rect, float opacity = 1) =>
        painter.Image(Loaded["highlight"].Id, rect, Whole, UiTheme.Faded(Color32.White, opacity));

    /// <summary>The surface with the frame around it, for <see cref="SkinFrame"/>.</summary>
    internal static Shape Framed(Rect rect)
    {
        var frame = Loaded["frame"];
        float corner = UiTheme.Look.FrameCorner, size = corner * UiTheme.Look.Pixel;
        float u = corner / frame.Width, v = corner / frame.Height;
        float[] xs = [rect.Min.X, rect.Min.X + size, rect.Max.X - size, rect.Max.X], ys = [rect.Min.Y, rect.Min.Y + size, rect.Max.Y - size, rect.Max.Y];
        float[] us = [0, u, 1 - u, 1], vs = [0, v, 1 - v, 1];
        var quads = new List<(Rect, Rect)>();
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
                quads.Add((Rect.FromTwoPos(new EPos2(xs[column], ys[row]), new EPos2(xs[column + 1], ys[row + 1])),
                    Rect.FromTwoPos(new EPos2(us[column], vs[row]), new EPos2(us[column + 1], vs[row + 1]))));
        // The surface ends under the frame, whose edge may be ragged.
        return new Shape.Vec([Tiled("surface", rect.Shrink(UiTheme.Look.Pixel), Color32.White), Quads(frame.Id, quads, Color32.White)]);
    }

    private static Shape Tiled(string name, Rect rect, Color32 tint, EVec2 offset = default)
    {
        var picture = Loaded[name];
        float pixel = UiTheme.Look.Pixel;
        return Quads(picture.Id, [(rect, Rect.FromMinSize(new EPos2(offset.X, offset.Y),
            new EVec2(rect.Width / (picture.Width * pixel), rect.Height / (picture.Height * pixel))))], tint);
    }

    private static Shape Quads(TextureId texture, List<(Rect Rect, Rect Uv)> quads, Color32 tint)
    {
        var vertices = ImmutableArray.CreateBuilder<Vertex>(quads.Count * 4);
        var indices = ImmutableArray.CreateBuilder<uint>(quads.Count * 6);
        foreach (var (rect, uv) in quads)
        {
            uint first = (uint)vertices.Count;
            Add(rect.Min.X, rect.Min.Y, uv.Min.X, uv.Min.Y);
            Add(rect.Max.X, rect.Min.Y, uv.Max.X, uv.Min.Y);
            Add(rect.Min.X, rect.Max.Y, uv.Min.X, uv.Max.Y);
            Add(rect.Max.X, rect.Max.Y, uv.Max.X, uv.Max.Y);
            indices.AddRange(first, first + 1, first + 2, first + 2, first + 1, first + 3);
        }
        return new Shape.Mesh(new Mesh { Vertices = vertices.ToImmutable(), Indices = indices.ToImmutable(), TextureId = texture });

        void Add(float x, float y, float u, float v) => vertices.Add(new Vertex { Pos = new EPos2(x, y), Uv = new EPos2(u, v), Color = tint });
    }
}

/// <summary>What <see cref="Egui.Containers.Frame"/> is with a plain color, with the pictures of the look.</summary>
internal readonly record struct SkinFrame(float Margin)
{
    public void Show(Ui ui, Action<Ui> content)
    {
        // Its size is known only afterwards, but it has to be drawn first.
        var place = ui.Painter.Add(new Shape.Noop());
        var response = new Egui.Containers.Frame { InnerMargin = Egui.Margin.Same((sbyte)(Margin + UiTheme.Look.Pixel * 3)) }.Show(ui, content).Response;
        ui.Painter.Set(place, UiSkin.Framed(response.Rect));
    }
}
