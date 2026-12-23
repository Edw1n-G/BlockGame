using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain;
using Egui;
using StbImageSharp;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// Top-down map of the loaded terrain around the player in the top-right corner (north up), with an arrow for the
/// view direction. Rebuilt a few times per second on a worker thread (the scan took ~5 ms, which made the main
/// thread hitch every 0.4 s); drawn with nearest sampling for chunky pixels.
/// </summary>
internal sealed class Minimap
{
    /// <summary>Blocks across the map (one texture pixel each).</summary>
    public const int Blocks = 96;
    /// <summary>Screen size of the map in points.</summary>
    public const float DisplaySize = 192;
    /// <summary>The map starts scanning this far above the eyes, so hills just above the player still show.</summary>
    public const int ScanAbove = 24;
    private const double RebuildSeconds = 0.4;

    /// <summary>Toggled with M; not saved.</summary>
    public static bool Visible { get; set; } = true;

    private TextureHandle? _texture;
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private (byte R, byte G, byte B)[]? _colors;
    private ushort _waterId;
    private Task<byte[]>? _pending;

    public void Draw(Context ctx, World world, BlockRegistry registry, System.Numerics.Vector3 eye, System.Numerics.Vector3 front)
    {
        if (!Visible) return;
        if (_pending is { IsCompleted: true } done)
        {
            _pending = null;
            if (done.IsCompletedSuccessfully) Upload(ctx, done.Result);
            else Console.Error.WriteLine($"[Minimap] Rebuild failed: {done.Exception?.GetBaseException().Message}");
        }
        if (_pending == null && (!_clock.IsRunning || _clock.Elapsed.TotalSeconds >= RebuildSeconds))
        {
            _pending = StartRebuild(world, registry, eye);
            _clock.Restart();
        }
        if (_texture is not { } texture) return;

        var screen = ctx.ContentRect;
        var rect = Rect.FromMinSize(new EPos2(screen.Max.X - DisplaySize - 12, screen.Min.Y + 12), new EVec2(DisplaySize, DisplaySize));
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("minimap")));
        painter.Rect(rect.Expand(3), CornerRadius.Same(2), Color32.FromBlackAlpha(170), new Stroke(1, Color32.FromGray(90)), StrokeKind.Outside);
        painter.Image(Egui.Load.SizedTexture.FromHandle(texture).Id, rect, Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);

        // The player is the centre pixel; the arrow follows the horizontal view direction (x right, z down = south).
        var center = new EPos2((rect.Min.X + rect.Max.X) / 2, (rect.Min.Y + rect.Max.Y) / 2);
        var dir = new System.Numerics.Vector2(front.X, front.Z);
        if (dir.LengthSquared() > 1e-6f) dir = System.Numerics.Vector2.Normalize(dir) * 12;
        painter.Arrow(center - new EVec2(dir.X * 0.5f, dir.Y * 0.5f), new EVec2(dir.X, dir.Y), new Stroke(3, Color32.FromBlackAlpha(200)));
        painter.Arrow(center - new EVec2(dir.X * 0.5f, dir.Y * 0.5f), new EVec2(dir.X, dir.Y), new Stroke(1.5f, Color32.FromRgb(255, 220, 80)));
        painter.Text(new EPos2(center.X, rect.Min.Y + 2), Align2.CenterTop, PlaceTexts.Point(0), new FontId(12, new FontFamily.Proportional()), Color32.FromGray(230));
    }

    // Block reads are thread-safe (meshing reads the same chunks on workers); unloaded columns stay transparent.
    private Task<byte[]> StartRebuild(World world, BlockRegistry registry, System.Numerics.Vector3 eye)
    {
        _colors ??= BlockColors(registry, out _waterId);
        var colors = _colors;
        ushort water = _waterId;
        int x = (int)MathF.Floor(eye.X), z = (int)MathF.Floor(eye.Z), top = (int)MathF.Floor(eye.Y) + ScanAbove;
        return Task.Run(() => MinimapImage.Build(Blocks, x, z, top,
            world.GetBlockAt, id => id < colors.Length ? colors[id] : ((byte)255, (byte)0, (byte)255), water));
    }

    private void Upload(Context ctx, byte[] pixels)
    {
        var image = ColorImage.FromRgbaUnmultiplied(new((nuint)Blocks, (nuint)Blocks), [.. pixels]);
        if (_texture == null) _texture = ctx.LoadTexture("minimap", new ImageData.Color(image), TextureOptions.Nearest);
        else _texture.Set(new ImageData.Color(image), TextureOptions.Nearest);
    }

    /// <summary>Average color of each block's top texture (index = block id).</summary>
    private static (byte, byte, byte)[] BlockColors(BlockRegistry registry, out ushort waterId)
    {
        waterId = registry.FluidId;
        var colors = new (byte, byte, byte)[registry.BlockCount];
        var cache = new Dictionary<int, (byte, byte, byte)>();
        for (ushort id = 1; id < colors.Length; id++)
        {
            int layer = registry.Get(id, BlockRegistry.Top);
            if (!cache.TryGetValue(layer, out var color))
            {
                color = (128, 128, 128);
                try
                {
                    var image = ImageResult.FromMemory(File.ReadAllBytes(registry.TexturePaths[layer]), ColorComponents.RedGreenBlueAlpha);
                    long r = 0, g = 0, b = 0, n = 0;
                    for (int i = 0; i < image.Data.Length; i += 4)
                    {
                        if (image.Data[i + 3] < 128) continue;
                        r += image.Data[i]; g += image.Data[i + 1]; b += image.Data[i + 2]; n++;
                    }
                    if (n > 0) color = ((byte)(r / n), (byte)(g / n), (byte)(b / n));
                }
                catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException) { }
                cache[layer] = color;
            }
            colors[id] = color;
        }
        return colors;
    }
}
