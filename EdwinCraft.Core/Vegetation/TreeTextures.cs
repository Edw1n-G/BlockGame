namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// The texture layers of tree meshes. The first <see cref="BarkLayers"/> are barks, which are block textures with material maps
/// (<see cref="BarkTexture"/>). The others are small procedural RGBA textures in the game's low-resolution look: leaf cards
/// (transparent where there is no leaf) and the skin of fruit. Layer order matches <see cref="BarkLayer"/> and <see cref="LeafLayer"/>.
/// </summary>
public static class TreeTextures
{
    public const int Size = 32;
    public const int LayerCount = 7;
    public const int BarkLayers = 3;
    public const ushort FruitLayer = 5;

    public static int BarkLayer(BarkKind bark) => (int)bark;

    /// <summary>The block texture that shows a bark. Null for the one of the log block, which trees give when felled.</summary>
    public static string? BarkTexture(BarkKind bark) => bark == BarkKind.Oak ? null : $"{Content.ContentFolders.CoreNamespace}:{bark.ToString().ToLowerInvariant()}_bark";

    public static int LeafLayer(LeafKind leaf) => leaf == LeafKind.Blossom ? 6 : 3 + (int)leaf;

    /// <summary>Whether a layer is a leaf card, with holes between the leaves.</summary>
    public static bool IsLeafLayer(int layer) => layer is >= 3 and < FruitLayer;

    /// <summary>All layers behind the barks, each Size×Size RGBA, one after another.</summary>
    public static byte[] Generate()
    {
        var data = new byte[(LayerCount - BarkLayers) * Size * Size * 4];
        for (int layer = BarkLayers; layer < LayerCount; layer++)
        {
            var span = data.AsSpan((layer - BarkLayers) * Size * Size * 4, Size * Size * 4);
            switch (layer)
            {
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
