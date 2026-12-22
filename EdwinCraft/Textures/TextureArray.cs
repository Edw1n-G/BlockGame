using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;
using StbImageSharp;

namespace EdwinCraft.Textures;

/// <summary>The block textures as one 2D texture array, one layer each.</summary>
public sealed class TextureArray : IDisposable
{
    /// <summary>Crisp texels at every distance, also seen at a flat angle; no blending between neighboring blocks.</summary>
    private static readonly Sampling Sampling = Sampling.Nearest with { Anisotropy = 16 };

    private const string GlowName = "uBlockGlow", MaterialName = "uBlockMaterial";
    private readonly Gpu _gpu;

    public GpuTexture Texture { get; }
    /// <summary>How strongly each texel shines by itself (block_glow.glsl), 0 for blocks that give no light. All shaders find it.</summary>
    public GpuTexture Glow { get; }
    /// <summary>Bumps, smoothness and metal of each texel (block_material.glsl). All shaders find it.</summary>
    public GpuTexture Material { get; }

    /// <summary>Creates a texture array from a nonempty set of equally sized images.</summary>
    /// <param name="glow">How strongly each image's block shines, 0..1.</param>
    /// <param name="materials">How smooth each image's block is and whether it is metal, 0..1.</param>
    public TextureArray(Gpu gpu, IReadOnlyList<string> texturePaths, IReadOnlyList<float> glow, IReadOnlyList<(float Smoothness, float Metal)> materials)
    {
        if (texturePaths.Count == 0) throw new ArgumentException("At least one texture is required.", nameof(texturePaths));

        _gpu = gpu;
        ImageResult first = LoadImage(texturePaths[0]);
        var (width, height) = ((uint)first.Width, (uint)first.Height);
        Texture = new(gpu, Format.R8G8B8A8Unorm, width, height, Sampling, GpuTexture.MipsFor(width, height), layers: (uint)texturePaths.Count);
        Glow = new(gpu, Format.R8Unorm, width, height, Sampling, Texture.Mips, layers: (uint)texturePaths.Count);
        Material = new(gpu, Format.R8G8B8A8Unorm, width, height, Sampling, Texture.Mips, layers: (uint)texturePaths.Count);
        for (int i = 0; i < texturePaths.Count; i++)
        {
            ImageResult image = i == 0 ? first : LoadImage(texturePaths[i]);
            if (image.Width != width || image.Height != height)
            {
                Dispose();
                throw new InvalidDataException(
                    $"Texture size mismatch: '{texturePaths[i]}' is {image.Width}x{image.Height}; expected {width}x{height}.");
            }
            byte[] texels = FlipRows(image);
            Texture.Write<byte>(texels, (uint)i);
            Glow.Write<byte>(GlowOf(texels, glow[i]), (uint)i);
            Material.Write<byte>(MaterialOf(texels, (int)width, materials[i].Smoothness, materials[i].Metal), (uint)i);
        }
        Texture.GenerateMips();
        Glow.GenerateMips();
        Material.GenerateMips();
        gpu.SharedTextures[GlowName] = Glow;
        gpu.SharedTextures[MaterialName] = Material;
    }

    /// <summary>
    /// Makes the material from the picture, so nobody has to paint it: bright texels stand out and dark ones lie deeper, and
    /// dark ones (joints, scratches) are less smooth. Per texel the slope along u and v (128 is flat), smoothness and metal.
    /// </summary>
    internal static byte[] MaterialOf(ReadOnlySpan<byte> texels, int width, float smoothness, float metal)
    {
        const float depth = 1.1f;
        int count = texels.Length / 4, height = count / width;
        var heights = new float[count];
        for (int i = 0; i < count; i++) heights[i] = (0.3f * texels[i * 4] + 0.59f * texels[i * 4 + 1] + 0.11f * texels[i * 4 + 2]) / 255f;
        float average = heights.Average();
        var material = new byte[texels.Length];
        for (int i = 0; i < count; i++)
        {
            int x = i % width, y = i / width;
            // The picture goes on at the other side, as it does on the next block.
            float alongU = heights[y * width + (x + 1) % width] - heights[y * width + (x + width - 1) % width];
            float alongV = heights[(y + 1) % height * width + x] - heights[(y + height - 1) % height * width + x];
            material[i * 4] = Slope(alongU);
            material[i * 4 + 1] = Slope(alongV);
            material[i * 4 + 2] = (byte)MathF.Round(255 * smoothness * Math.Clamp(1 + 1.5f * (heights[i] - average), 0.4f, 1));
            material[i * 4 + 3] = (byte)MathF.Round(255 * metal);
        }
        return material;
        static byte Slope(float difference) => (byte)(128 + MathF.Round(127 * Math.Clamp(depth * difference, -1, 1)));
    }

    /// <summary>The bright texels of a block that gives light shine; the frame of a lamp and the crust on lava do not.</summary>
    internal static byte[] GlowOf(ReadOnlySpan<byte> texels, float strength)
    {
        var glow = new byte[texels.Length / 4];
        if (strength <= 0) return glow;
        for (int i = 0; i < glow.Length; i++)
        {
            float brightest = Math.Max(texels[i * 4], Math.Max(texels[i * 4 + 1], texels[i * 4 + 2])) / 255f;
            float share = Math.Clamp((brightest - 0.5f) / 0.4f, 0, 1);
            glow[i] = (byte)MathF.Round(255 * strength * share);
        }
        return glow;
    }

    private static ImageResult LoadImage(string path) => ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);

    /// <summary>Turns the image over: the shaders count texture coordinates of blocks from the bottom.</summary>
    private static byte[] FlipRows(ImageResult image)
    {
        int rowBytes = image.Width * 4;
        byte[] flipped = new byte[image.Data.Length];
        for (int row = 0; row < image.Height; row++)
            System.Buffer.BlockCopy(image.Data, row * rowBytes, flipped, (image.Height - 1 - row) * rowBytes, rowBytes);
        return flipped;
    }

    public void Dispose()
    {
        if (_gpu.SharedTextures.GetValueOrDefault(GlowName) == Glow) _gpu.SharedTextures.Remove(GlowName);
        if (_gpu.SharedTextures.GetValueOrDefault(MaterialName) == Material) _gpu.SharedTextures.Remove(MaterialName);
        Texture.Dispose();
        Glow.Dispose();
        Material.Dispose();
    }
}
