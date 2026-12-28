namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// Small procedural RGBA textures for trees, in the game's low-resolution look: three barks, three leaf cards
/// (transparent where there is no leaf) and the skin of fruit. Layer order matches <see cref="BarkLayer"/> and <see cref="LeafLayer"/>.
/// Generated, not loaded, so the headless tools and tests can build tree meshes without image files.
/// </summary>
public static class TreeTextures
{
    public const int Size = 32;
    public const int LayerCount = 7;
    public const ushort FruitLayer = 5;

    public static int BarkLayer(BarkKind bark) => (int)bark;
    public static int LeafLayer(LeafKind leaf) => leaf == LeafKind.Blossom ? 6 : 3 + (int)leaf;

    /// <summary>Whether a layer is a leaf card, with holes between the leaves.</summary>
    public static bool IsLeafLayer(int layer) => layer is >= 3 and < FruitLayer;

    /// <summary>All layers, each Size×Size RGBA, one after another.</summary>
    public static byte[] Generate()
    {
        var data = new byte[LayerCount * Size * Size * 4];
        for (int layer = 0; layer < LayerCount; layer++)
        {
            var span = data.AsSpan(layer * Size * Size * 4, Size * Size * 4);
            switch (layer)
            {
                case 0: Oak(span); break;
                case 1: Birch(span); break;
                case 2: Spruce(span); break;
                case 3: Broad(span, 0.78f, 0.95f, 0.62f); break;
                case 4: Needle(span); break;
                case FruitLayer: Fruit(span); break;
                // The same clump without any green in it, so the species' colour shows as it is.
                default: Broad(span, 1, 0.97f, 1); break;
            }
        }
        return data;
    }

    private static float Hash(int x, int y, int salt)
    {
        uint h = (uint)(x * 374761393 + y * 668265263 + salt * 982451653);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
    }

    // Value noise that tiles over the texture.
    private static float Noise(float x, float y, int cells, int salt)
    {
        float fx = x * cells / Size, fy = y * cells / Size;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        float Corner(int cx, int cy) => Hash(((cx % cells) + cells) % cells, ((cy % cells) + cells) % cells, salt);
        float a = Corner(x0, y0), b = Corner(x0 + 1, y0), c = Corner(x0, y0 + 1), d = Corner(x0 + 1, y0 + 1);
        return a + (b - a) * tx + (c - a) * ty + (a - b - c + d) * tx * ty;
    }

    private static void Put(Span<byte> span, int x, int y, float r, float g, float b, float a = 1)
    {
        int i = (y * Size + x) * 4;
        span[i] = (byte)Math.Clamp(r * 255, 0, 255);
        span[i + 1] = (byte)Math.Clamp(g * 255, 0, 255);
        span[i + 2] = (byte)Math.Clamp(b * 255, 0, 255);
        span[i + 3] = (byte)Math.Clamp(a * 255, 0, 255);
    }

    // Around a fruit from left to right, stalk to bottom from row 0 on: a light side, a dark hollow at the stalk. The species colours it.
    private static void Fruit(Span<byte> span)
    {
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float v = 1.05f - 0.45f * y / Size + 0.08f * Hash(x, y, 10);
            if (y < 4) v *= 0.45f;
            bool shine = x % 16 is > 3 and < 7 && y is > 9 and < 13;
            Put(span, x, y, shine ? 1.3f : v, shine ? 1.3f : v, shine ? 1.3f : v);
        }
    }

    // Deep vertical furrows with lighter ridges.
    private static void Oak(Span<byte> span)
    {
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float ridge = Noise(x, y * 0.25f, 8, 1);
            float furrow = MathF.Abs(MathF.Sin((x + Noise(x, y, 4, 2) * 6) * MathF.PI / 4));
            float v = 0.55f + 0.35f * ridge * furrow + 0.12f * Hash(x, y, 3);
            if (furrow < 0.25f) v *= 0.55f;
            Put(span, x, y, 0.43f * v, 0.31f * v, 0.2f * v);
        }
    }

    // White with dark horizontal lenticels and a few black patches.
    private static void Birch(Span<byte> span)
    {
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float v = 0.86f + 0.1f * Noise(x, y, 8, 4);
            float dash = Hash(x / 5, y, 5);
            if (dash > 0.86f && y % 4 != 0) v = 0.2f;
            if (Noise(x, y, 4, 6) > 0.78f) v = 0.15f + 0.1f * Hash(x, y, 7);
            Put(span, x, y, v, v * 0.98f, v * 0.93f);
        }
    }

    // Reddish brown scales.
    private static void Spruce(Span<byte> span)
    {
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            int row = y / 4;
            float scale = Hash((x + row * 3) / 5, row, 8);
            float v = 0.5f + 0.35f * scale + 0.1f * Hash(x, y, 9);
            if (y % 4 == 3) v *= 0.6f;
            Put(span, x, y, 0.42f * v, 0.27f * v, 0.18f * v);
        }
    }

    // A loose clump of small leaves around the centre, light on top, transparent between.
    private static void Broad(Span<byte> span, float red, float green, float blue)
    {
        span.Clear();
        var r = new TreeRandom(11);
        for (int leaf = 0; leaf < 34; leaf++)
        {
            float angle = r.Float() * MathF.Tau, distance = MathF.Sqrt(r.Float()) * 12.5f;
            float cx = 16 + MathF.Cos(angle) * distance, cy = 16 + MathF.Sin(angle) * distance;
            float tilt = r.Float() * MathF.PI;
            float shade = 0.55f + 0.45f * r.Float() - (cy - 16) / 64f;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                float u = dx * MathF.Cos(tilt) + dy * MathF.Sin(tilt);
                float v = -dx * MathF.Sin(tilt) + dy * MathF.Cos(tilt);
                if (u * u / 9f + v * v / 3.2f > 1) continue;
                float vein = MathF.Abs(v) < 0.5f ? 0.85f : 1f;
                float s = shade * vein;
                Put(span, x, y, red * s, green * s, blue * s);
            }
        }
    }

    // A spray: a twig down the middle with needles angled out on both sides.
    private static void Needle(Span<byte> span)
    {
        span.Clear();
        var r = new TreeRandom(23);
        for (int y = 2; y < Size - 1; y++)
        {
            int twig = 16 + (int)MathF.Round(MathF.Sin(y * 0.2f));
            Put(span, twig, y, 0.45f, 0.38f, 0.28f);
            float reach = 11 * MathF.Sin(MathF.PI * (y - 1) / (Size - 2)) + 2;
            for (int side = -1; side <= 1; side += 2)
            {
                if (r.Float() < 0.2f) continue;
                float shade = 0.6f + 0.4f * r.Float();
                for (int k = 1; k < reach; k++)
                {
                    int x = twig + side * k;
                    int yy = y + k / 3;
                    if (x < 0 || x >= Size || yy >= Size) break;
                    Put(span, x, yy, 0.62f * shade, 0.88f * shade, 0.66f * shade);
                }
            }
        }
    }
}
