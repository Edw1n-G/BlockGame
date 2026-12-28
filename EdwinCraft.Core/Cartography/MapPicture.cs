using EdwinCraft.Core.Content;

namespace EdwinCraft.Core.Cartography;

/// <summary>Makes the picture of a <see cref="PaintedMap"/>: paper with a grain, thin paint that lets it through, and ink. One pixel per cell, north is up.</summary>
public static class MapPicture
{
    /// <summary>RGBA of the cells from (<paramref name="left"/>, <paramref name="top"/>) on, row by row.</summary>
    public static byte[] Paint(PaintedMap map, MapPaints paints, int left, int top, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        var ink = paints.All[MapPaints.Ink].Color;
        for (int row = 0; row < height; row++)
        for (int column = 0; column < width; column++)
        {
            int x = left + column, z = top + row;
            float grain = Grain(x, z);
            var color = Shade(paints.Paper, 1 + 0.05f * grain);
            var land = map.Land(x, z);
            if (!land.IsBlank)
            {
                if (land.Colored)
                    color = Shade(Mix(color, paints.All[land.Paint].Color, 0.88f), (land.Relief switch { MapRelief.Lit => 1.12f, MapRelief.Shaded => 0.84f, _ => 1 }) + 0.05f * grain);
                else
                {
                    // Only sketched: slopes are hatched.
                    color = Shade(color, 0.93f);
                    if (land.Relief == MapRelief.Shaded && (x + z) % 3 == 0) color = Mix(color, ink, 0.4f);
                }
                if (land.Line) color = Mix(color, ink, land.Colored ? 0.45f : 0.65f);
            }
            if (map.Drawn(x, z) is { } drawn) color = Shade(Mix(color, paints.All[drawn].Color, 0.95f), 1 + 0.04f * grain);
            int at = (row * width + column) * 4;
            (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (color.R, color.G, color.B, 255);
        }
        return pixels;
    }

    // Any value from -1 to 1 that stays the same for a cell.
    private static float Grain(int x, int z)
    {
        uint hash = (uint)(x * 374761393 + z * 668265263);
        hash = (hash ^ hash >> 13) * 1274126177;
        return ((hash ^ hash >> 16) & 0xFF) / 127.5f - 1;
    }

    private static UiColor Shade(UiColor color, float by) => new(Byte(color.R * by), Byte(color.G * by), Byte(color.B * by));
    private static UiColor Mix(UiColor from, UiColor to, float t) => new(Byte(from.R + (to.R - from.R) * t), Byte(from.G + (to.G - from.G) * t), Byte(from.B + (to.B - from.B) * t));
    private static byte Byte(float value) => (byte)Math.Clamp(value, 0, 255);
}
