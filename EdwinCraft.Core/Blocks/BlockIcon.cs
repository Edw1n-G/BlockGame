namespace EdwinCraft.Core.Blocks;

/// <summary>An RGBA8 image (row-major, 4 bytes per pixel, top row first).</summary>
public readonly record struct RgbaImage(int Width, int Height, byte[] Pixels)
{
    /// <summary>Reads one pixel; coordinates are clamped to the image.</summary>
    public (byte R, byte G, byte B, byte A) At(int x, int y)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        int i = (y * Width + x) * 4;
        return (Pixels[i], Pixels[i + 1], Pixels[i + 2], Pixels[i + 3]);
    }
}

/// <summary>
/// Draws a small isometric cube from a block's face textures, for the hotbar.
/// Pure CPU rasterization so it needs no GL state and can be unit tested.
/// </summary>
public static class BlockIcon
{
    /// <summary>Brightness of the visible faces, close to the terrain's per-face shading (top, front, right).</summary>
    public const float TopShade = 1.0f, LeftShade = 0.85f, RightShade = 0.7f;

    /// <summary>A picture seen from the front in the middle of the icon, <paramref name="width"/> times as wide as high: a door.</summary>
    public static RgbaImage RenderFlat(int size, RgbaImage picture, float width)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        var pixels = new byte[size * size * 4];
        int columns = Math.Clamp((int)(size * width), 1, size), left = (size - columns) / 2;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < columns; x++)
        {
            var c = picture.At((x * 2 + 1) * picture.Width / (2 * columns), (y * 2 + 1) * picture.Height / (2 * size));
            int i = (y * size + left + x) * 4;
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = c;
        }
        return new RgbaImage(size, size, pixels);
    }

    /// <summary>
    /// Renders a <paramref name="size"/> x <paramref name="size"/> icon: top face as a rhombus in the upper half,
    /// the front face lower left and the right face lower right. Textures are sampled nearest-neighbour (PSX look);
    /// edges are smoothed with <paramref name="samples"/> x <paramref name="samples"/> supersampling. A <paramref name="height"/> below 1 draws a lower box, such as a slab.
    /// </summary>
    public static RgbaImage Render(int size, RgbaImage top, RgbaImage left, RgbaImage right, int samples = 4, float height = 1)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        if (samples <= 0) throw new ArgumentOutOfRangeException(nameof(samples));
        var pixels = new byte[size * size * 4];
        float s = size;
        int count = samples * samples;
        for (int py = 0; py < size; py++)
        for (int px = 0; px < size; px++)
        {
            // Premultiplied accumulation so transparent samples do not darken edges.
            float r = 0, g = 0, b = 0, a = 0;
            for (int sy = 0; sy < samples; sy++)
            for (int sx = 0; sx < samples; sx++)
            {
                float x = (px + (sx + 0.5f) / samples) / s;
                float y = (py + (sy + 0.5f) / samples) / s;
                if (!Sample(x, y, height, top, left, right, out var c, out float shade)) continue;
                float alpha = c.A / 255f;
                r += c.R * shade * alpha; g += c.G * shade * alpha; b += c.B * shade * alpha; a += alpha;
            }
            if (a <= 0) continue;
            int i = (py * size + px) * 4;
            pixels[i] = (byte)Math.Clamp(MathF.Round(r / a), 0, 255);
            pixels[i + 1] = (byte)Math.Clamp(MathF.Round(g / a), 0, 255);
            pixels[i + 2] = (byte)Math.Clamp(MathF.Round(b / a), 0, 255);
            pixels[i + 3] = (byte)Math.Clamp(MathF.Round(a / count * 255f), 0, 255);
        }
        return new RgbaImage(size, size, pixels);
    }

    // x, y in 0..1 of the icon. Top rhombus: (0.5,0) (1,0.25) (0.5,0.5) (0,0.25).
    // Left face: (0,0.25) (0.5,0.5) (0.5,1) (0,0.75). Right face: (0.5,0.5) (1,0.25) (1,0.75) (0.5,1).
    private static bool Sample(float x, float y, float height, RgbaImage top, RgbaImage left, RgbaImage right,
        out (byte R, byte G, byte B, byte A) color, out float shade)
    {
        // A lower box stands in the middle of the icon: its top is that much further down, its bottom that much higher.
        y -= (1 - height) * 0.25f;
        // Top: P = (0.5,0) + u*(0.5,0.25) + v*(-0.5,0.25)  =>  u = x - 0.5 + 2y, v = 2y - (x - 0.5).
        float dx = x - 0.5f;
        float u = dx + 2 * y, v = 2 * y - dx;
        if (u >= 0 && u < 1 && v >= 0 && v < 1)
        {
            color = Texel(top, u, v); shade = TopShade; return true;
        }
        if (x < 0.5f)
        {
            // Left: P = (0,0.25) + u*(0.5,0.25) + v*(0,0.5)  =>  u = 2x, v = (y - 0.25 - x/2) * 2.
            u = 2 * x; v = (y - 0.25f - x * 0.5f) * 2;
            if (v >= 0 && v < height) { color = Texel(left, u, v + 1 - height); shade = LeftShade; return true; }
        }
        else
        {
            // Right: P = (0.5,0.5) + u*(0.5,-0.25) + v*(0,0.5)  =>  u = 2(x-0.5), v = (y - 0.5 + u/4) * 2.
            u = 2 * dx; v = (y - 0.5f + u * 0.25f) * 2;
            if (v >= 0 && v < height) { color = Texel(right, u, v + 1 - height); shade = RightShade; return true; }
        }
        color = default; shade = 0; return false;
    }

    private static (byte R, byte G, byte B, byte A) Texel(RgbaImage image, float u, float v)
        => image.At((int)(u * image.Width), (int)(v * image.Height));
}
