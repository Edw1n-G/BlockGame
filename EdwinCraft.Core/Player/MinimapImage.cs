namespace EdwinCraft.Core.Player;

/// <summary>
/// Builds a top-down map image of the terrain around a point: one pixel per block column, the color of the
/// highest block, water tinted darker with depth, and simple relief shading (slopes facing north are lit).
/// Pure logic over a block lookup, so it is unit testable; the caller turns the RGBA bytes into a texture.
/// </summary>
public static class MinimapImage
{
    /// <summary>How far below the scan start a column is searched before it counts as empty (transparent).</summary>
    public const int ScanDepth = 64;
    /// <summary>Water deeper than this many blocks is drawn in the darkest water tone.</summary>
    public const int MaxWaterShade = 12;

    /// <summary>
    /// Returns <paramref name="size"/>² RGBA pixels (row 0 = smallest Z, column 0 = smallest X) for the square centred on
    /// (<paramref name="centerX"/>, <paramref name="centerZ"/>), scanning each column down from <paramref name="topY"/>.
    /// </summary>
    /// <param name="getBlock">Block at a world position; 0 for air and unloaded cells.</param>
    /// <param name="colorOf">Map color of a block id.</param>
    /// <param name="waterId">Fluid block id (0 for none): drawn see-through over the floor below it.</param>
    public static byte[] Build(int size, int centerX, int centerZ, int topY, Func<int, int, int, ushort> getBlock,
        Func<ushort, (byte R, byte G, byte B)> colorOf, ushort waterId)
    {
        var pixels = new byte[size * size * 4];
        var heights = new int?[size + 1];
        int half = size / 2;
        // Heights of the previous row (one block further north) for the relief shading.
        for (int px = 0; px < size; px++) heights[px] = SurfaceHeight(centerX - half + px, centerZ - half - 1, topY, getBlock, waterId);

        for (int pz = 0; pz < size; pz++)
        {
            int z = centerZ - half + pz;
            for (int px = 0; px < size; px++)
            {
                int x = centerX - half + px;
                int? north = heights[px];
                var (height, block, waterDepth) = Column(x, z, topY, getBlock, waterId);
                heights[px] = height;
                if (block == 0 && waterDepth == 0) continue; // nothing loaded or found: transparent

                var (r, g, b) = block != 0 ? colorOf(block) : colorOf(waterId);
                float shade = 1f;
                if (north is { } n && height is { } h) shade = h > n ? 1.15f : h < n ? 0.82f : 1f;
                if (waterDepth > 0)
                {
                    var water = colorOf(waterId);
                    float t = 0.55f + 0.45f * Math.Min(waterDepth, MaxWaterShade) / MaxWaterShade;
                    r = Mix(r, water.R, t); g = Mix(g, water.G, t); b = Mix(b, water.B, t);
                    shade = 1f - 0.35f * Math.Min(waterDepth, MaxWaterShade) / MaxWaterShade;
                }
                int i = (pz * size + px) * 4;
                pixels[i] = Scale(r, shade);
                pixels[i + 1] = Scale(g, shade);
                pixels[i + 2] = Scale(b, shade);
                pixels[i + 3] = 255;
            }
        }
        return pixels;
    }

    private static int? SurfaceHeight(int x, int z, int topY, Func<int, int, int, ushort> getBlock, ushort waterId)
        => Column(x, z, topY, getBlock, waterId).Height;

    // Top of the column: the first non-air block below topY. Water is looked through to the floor
    // (Height is the water surface so the sea stays flat in the relief shading).
    private static (int? Height, ushort Block, int WaterDepth) Column(int x, int z, int topY, Func<int, int, int, ushort> getBlock, ushort waterId)
    {
        int? surface = null;
        int depth = 0;
        for (int y = topY; y > topY - ScanDepth; y--)
        {
            ushort block = getBlock(x, y, z);
            if (block == 0) { if (surface != null) return (surface, 0, depth); continue; }
            if (waterId != 0 && block == waterId)
            {
                surface ??= y;
                depth++;
                continue;
            }
            return (surface ?? y, block, depth);
        }
        return (surface, 0, depth);
    }

    private static byte Mix(byte a, byte b, float t) => (byte)Math.Clamp(a + (b - a) * t, 0, 255);
    private static byte Scale(byte c, float s) => (byte)Math.Clamp(c * s, 0, 255);
}
