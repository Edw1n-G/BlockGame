using System.Numerics;
using EdwinCraft.Core.Blocks.Models;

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

    /// <summary>The image in the middle of another size: cut off, or with nothing around it.</summary>
    public RgbaImage Middle(int width, int height)
    {
        if (width == Width && height == Height) return this;
        var pixels = new byte[width * height * 4];
        int left = (width - Width) / 2, top = (height - Height) / 2;
        for (int y = Math.Max(0, top); y < Math.Min(height, top + Height); y++)
        for (int x = Math.Max(0, left); x < Math.Min(width, left + Width); x++)
            Array.Copy(Pixels, ((y - top) * Width + x - left) * 4, pixels, (y * width + x) * 4, 4);
        return new RgbaImage(width, height, pixels);
    }
}

/// <summary>
/// Draws a small isometric cube from a block's face textures, for the hotbar.
/// Pure CPU rasterization so it needs no graphics card and can be unit tested.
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
    /// A picture whose object lies from the lower left to the upper right corner, like a tool with a long handle, turned
    /// upright so that it fills a high and narrow icon.
    /// </summary>
    public static RgbaImage RenderUpright(int width, int height, RgbaImage picture)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            // From the middle, in lengths of the diagonal; (1, -1) in the picture is up in the icon.
            float along = 0.5f - (y + 0.5f) / height, across = (x + 0.5f - width / 2f) / height;
            float u = 0.5f + along + across, v = 0.5f - along + across;
            if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
            int i = (y * width + x) * 4;
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = picture.At((int)(u * picture.Width), (int)(v * picture.Height));
        }
        return new RgbaImage(width, height, pixels);
    }

    /// <summary>
    /// Renders a <paramref name="size"/> x <paramref name="size"/> icon: top face as a rhombus in the upper half,
    /// the front face lower left and the right face lower right. Textures are sampled nearest-neighbour (PSX look);
    /// edges are smoothed with <paramref name="samples"/> x <paramref name="samples"/> supersampling. A <paramref name="shape"/> draws a slab or stairs.
    /// </summary>
    public static RgbaImage Render(int size, RgbaImage top, RgbaImage left, RgbaImage right, int samples = 4, BlockShape shape = BlockShape.Whole)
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
                if (!Sample(x, y, shape, top, left, right, out var c, out float shade)) continue;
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

    /// <summary>
    /// A 3D model, seen from the same side as the cubes and as large as the icon allows.
    /// <paramref name="pictureOf"/> gives the texture with a name.
    /// </summary>
    public static RgbaImage RenderModel(int size, BlockModel model, Func<string, RgbaImage> pictureOf, int samples = 4)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        if (samples <= 0) throw new ArgumentOutOfRangeException(nameof(samples));
        // Right, down and towards the viewer, who looks along (-1, -1, -1); see SampleBox.
        static Vector3 Seen(Vector3 p) => new((p.X - p.Z) / 2, (p.X + p.Z) / 4 - p.Y / 2, p.X + p.Y + p.Z);
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var quad in model.Quads)
            foreach (var corner in quad.Corners) (low, high) = (Vector3.Min(low, Seen(corner.Position)), Vector3.Max(high, Seen(corner.Position)));
        int wide = size * samples;
        float scale = 0.94f * wide / MathF.Max(MathF.Max(high.X - low.X, high.Y - low.Y), 0.01f);
        var middle = (low + high) / 2;

        var colors = new Vector4[wide * wide];
        var nearest = new float[wide * wide];
        Array.Fill(nearest, float.MinValue);
        foreach (var quad in model.Quads)
        {
            var normal = quad.Normal;
            float towards = normal.X + normal.Y + normal.Z;
            if (towards <= 0 && !quad.TwoSided) continue;
            if (towards < 0) normal = -normal;
            var part = normal * normal;
            float light = part.Y * (normal.Y > 0 ? TopShade : RightShade) + part.Z * LeftShade + part.X * RightShade;
            var picture = pictureOf(quad.Texture);
            Fill(quad.A, quad.B, quad.C);
            Fill(quad.A, quad.C, quad.D);

            void Fill(ModelCorner a, ModelCorner b, ModelCorner c)
            {
                Vector3 On(ModelCorner corner)
                {
                    var p = Seen(corner.Position);
                    return new((p.X - middle.X) * scale + wide / 2f, (p.Y - middle.Y) * scale + wide / 2f, p.Z);
                }
                Vector3 p = On(a), q = On(b), r = On(c);
                float area = (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
                if (MathF.Abs(area) < 1e-6f) return;
                int right = Math.Min(wide - 1, (int)MathF.Max(p.X, MathF.Max(q.X, r.X))), bottom = Math.Min(wide - 1, (int)MathF.Max(p.Y, MathF.Max(q.Y, r.Y)));
                for (int y = Math.Max(0, (int)MathF.Min(p.Y, MathF.Min(q.Y, r.Y))); y <= bottom; y++)
                for (int x = Math.Max(0, (int)MathF.Min(p.X, MathF.Min(q.X, r.X))); x <= right; x++)
                {
                    var at = new Vector2(x + 0.5f, y + 0.5f);
                    float ofB = ((at.X - p.X) * (r.Y - p.Y) - (at.Y - p.Y) * (r.X - p.X)) / area, ofC = ((q.X - p.X) * (at.Y - p.Y) - (q.Y - p.Y) * (at.X - p.X)) / area, ofA = 1 - ofB - ofC;
                    if (ofA < 0 || ofB < 0 || ofC < 0) continue;
                    float depth = ofA * p.Z + ofB * q.Z + ofC * r.Z;
                    if (depth <= nearest[y * wide + x]) continue;
                    var uv = ofA * a.Uv + ofB * b.Uv + ofC * c.Uv;
                    var texel = Texel(picture, uv.X, 1 - uv.Y);
                    if (texel.A < 128) continue;
                    float shade = light * (ofA * a.Shade + ofB * b.Shade + ofC * c.Shade);
                    nearest[y * wide + x] = depth;
                    colors[y * wide + x] = new(texel.R * shade, texel.G * shade, texel.B * shade, 1);
                }
            }
        }

        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var sum = Vector4.Zero;
            for (int sy = 0; sy < samples; sy++)
            for (int sx = 0; sx < samples; sx++) sum += colors[(y * samples + sy) * wide + x * samples + sx];
            if (sum.W <= 0) continue;
            int i = (y * size + x) * 4;
            for (int channel = 0; channel < 3; channel++) pixels[i + channel] = (byte)Math.Clamp(MathF.Round(sum[channel] / sum.W), 0, 255);
            pixels[i + 3] = (byte)MathF.Round(255 * sum.W / (samples * samples));
        }
        return new RgbaImage(size, size, pixels);
    }

    // x, y in 0..1 of the icon.
    private static bool Sample(float x, float y, BlockShape shape, RgbaImage top, RgbaImage left, RgbaImage right,
        out (byte R, byte G, byte B, byte A) color, out float shade)
    {
        // A slab lies in the middle of the icon instead of low.
        if (shape == BlockShape.LowerHalf) y += 0.125f;
        // A small block is drawn twice as large, with its middle in the middle of the icon.
        if (shape == BlockShape.Small) (x, y) = (0.25f + x / 2, 0.4f + y / 2);
        // The step of stairs stands on the first box, so it is in front of it.
        var boxes = BlockShapes.Boxes(shape);
        for (int i = boxes.Length - 1; i >= 0; i--)
            if (SampleBox(x, y, boxes[i], top, left, right, out color, out shade)) return true;
        color = default; shade = 0; return false;
    }

    // A point (u, v) of the block's floor, u along +X and v along +Z, at height h is at x = 0.5 + (u - v) / 2,
    // y = (u + v) / 4 + (1 - h) / 2. Seen are the top, the +Z side on the left and the +X side on the right.
    private static bool SampleBox(float x, float y, in PhysicsSystem.AABB box, RgbaImage top, RgbaImage left, RgbaImage right,
        out (byte R, byte G, byte B, byte A) color, out float shade)
    {
        float across = 2 * (x - 0.5f);
        float down = 2 * (y - 0.5f * (1 - box.MaxY)), u = down + across / 2, v = down - across / 2;
        if (u >= box.MinX && u < box.MaxX && v >= box.MinZ && v < box.MaxZ)
        {
            color = Texel(top, u, v); shade = TopShade; return true;
        }
        u = box.MaxZ + across;
        float h = 1 - 2 * (y - 0.25f * (u + box.MaxZ));
        if (u >= box.MinX && u < box.MaxX && h > box.MinY && h <= box.MaxY)
        {
            color = Texel(left, u, 1 - h); shade = LeftShade; return true;
        }
        v = box.MaxX - across;
        h = 1 - 2 * (y - 0.25f * (box.MaxX + v));
        if (v > box.MinZ && v <= box.MaxZ && h > box.MinY && h <= box.MaxY)
        {
            color = Texel(right, 1 - v, 1 - h); shade = RightShade; return true;
        }
        color = default; shade = 0; return false;
    }

    private static (byte R, byte G, byte B, byte A) Texel(RgbaImage image, float u, float v)
        => image.At((int)(u * image.Width), (int)(v * image.Height));
}
