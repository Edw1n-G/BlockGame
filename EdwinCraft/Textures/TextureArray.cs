using EdwinCraft.Core.Blocks;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;
using StbImageSharp;

namespace EdwinCraft.Textures;

/// <summary>The block textures as one 2D texture array, one layer each.</summary>
public sealed class TextureArray : IDisposable
{
    /// <summary>Crisp texels at every distance, also seen at a flat angle; no blending between neighboring blocks.</summary>
    private static readonly Sampling Sampling = Sampling.Nearest with { Anisotropy = 16 };

    private const string ColorName = "uBlockColor", GlowName = "uBlockGlow", MaterialName = "uBlockMaterial", HeightName = "uBlockHeight";
    private readonly Gpu _gpu;

    /// <summary>The pictures. Shaders whose own texture is another one find it as uBlockColor.</summary>
    public GpuTexture Texture { get; }
    /// <summary>How strongly each texel shines by itself (block_glow.glsl), 0 for blocks that give no light. All shaders find it.</summary>
    public GpuTexture Glow { get; }
    /// <summary>Bumps, smoothness and metal of each texel (block_material.glsl). All shaders find it.</summary>
    public GpuTexture Material { get; }
    /// <summary>How deep each texel lies in the block (block_relief.glsl): 1 at its face, 0 an eighth of a block below. All shaders find it.</summary>
    public GpuTexture Height { get; }

    /// <summary>Creates a texture array from a nonempty set of equally sized images.</summary>
    /// <param name="glow">How strongly each image's block shines, 0..1.</param>
    /// <param name="materials">How smooth each image's block is and whether it is metal, 0..1.</param>
    /// <param name="maps">The painted material maps of each image; what is missing is made from the image.</param>
    internal TextureArray(Gpu gpu, IReadOnlyList<string> texturePaths, IReadOnlyList<float> glow, IReadOnlyList<(float Smoothness, float Metal)> materials,
        IReadOnlyList<TextureMaps> maps)
    {
        if (texturePaths.Count == 0) throw new ArgumentException("At least one texture is required.", nameof(texturePaths));

        _gpu = gpu;
        ImageResult first = LoadImage(texturePaths[0]);
        var (width, height) = ((uint)first.Width, (uint)first.Height);
        Texture = new(gpu, Format.R8G8B8A8Unorm, width, height, Sampling, GpuTexture.MipsFor(width, height), layers: (uint)texturePaths.Count);
        Glow = new(gpu, Format.R8Unorm, width, height, Sampling, Texture.Mips, layers: (uint)texturePaths.Count);
        Material = new(gpu, Format.R8G8B8A8Unorm, width, height, Sampling, Texture.Mips, layers: (uint)texturePaths.Count);
        // Only one level: relief is drawn close by, where a texel is larger than a pixel.
        Height = new(gpu, Format.R8Unorm, width, height, Sampling.Nearest, layers: (uint)texturePaths.Count);
        for (int i = 0; i < texturePaths.Count; i++)
        {
            byte[] texels = Texels(texturePaths[i]);
            byte[]? normal = Map(maps[i].Normal), heights = Map(maps[i].Height), specular = Map(maps[i].Specular);
            Texture.Write<byte>(texels, (uint)i);
            Glow.Write<byte>(GlowOf(texels, glow[i]), (uint)i);
            byte[] material = MaterialOf(texels, (int)width, materials[i].Smoothness, materials[i].Metal);
            UseMaps(material, (int)width, normal, heights, specular);
            Material.Write<byte>(material, (uint)i);
            Height.Write<byte>(HeightOf(heights, texels.Length / 4), (uint)i);
        }
        Texture.GenerateMips();
        Glow.GenerateMips();
        Material.GenerateMips();
        gpu.SharedTextures[ColorName] = Texture;
        gpu.SharedTextures[GlowName] = Glow;
        gpu.SharedTextures[MaterialName] = Material;
        gpu.SharedTextures[HeightName] = Height;

        byte[]? Map(string? path) => path == null ? null : Texels(path);
        byte[] Texels(string path)
        {
            ImageResult image = path == texturePaths[0] ? first : LoadImage(path);
            if (image.Width == width && image.Height == height) return FlipRows(image);
            Dispose();
            throw new InvalidDataException($"Texture size mismatch: '{path}' is {image.Width}x{image.Height}; expected {width}x{height}.");
        }
    }

    /// <summary>How far down the black of a height map lies, in texels of a picture this wide; must match RELIEF_DEPTH in block_relief.glsl.</summary>
    internal static float DepthInTexels(int width) => width / 8f;

    /// <summary>Puts what the painted maps say (RGBA like the picture) in place of what was made from it. Without a normal map the height map gives the slopes.</summary>
    internal static void UseMaps(byte[] material, int width, byte[]? normal, byte[]? height, byte[]? specular)
    {
        int count = material.Length / 4, rows = count / width;
        for (int i = 0; i < count; i++)
        {
            if (normal != null)
            {
                // The slope is how far the surface rises per step; a normal leans the other way.
                float x = normal[i * 4] / 127.5f - 1, y = normal[i * 4 + 1] / 127.5f - 1, z = Math.Max(normal[i * 4 + 2] / 127.5f - 1, 0.1f);
                (material[i * 4], material[i * 4 + 1]) = (Slope(-x / z), Slope(-y / z));
            }
            else if (height != null)
            {
                int x = i % width, y = i / width;
                float perStep = DepthInTexels(width) / 2 / 255;
                material[i * 4] = Slope(perStep * (height[(y * width + (x + 1) % width) * 4] - height[(y * width + (x + width - 1) % width) * 4]));
                material[i * 4 + 1] = Slope(perStep * (height[((y + 1) % rows * width + x) * 4] - height[((y + rows - 1) % rows * width + x) * 4]));
            }
            if (specular != null) (material[i * 4 + 2], material[i * 4 + 3]) = (specular[i * 4], specular[i * 4 + 1]);
        }
    }

    /// <summary>The height map as one byte per texel; all at the face of the block without one.</summary>
    internal static byte[] HeightOf(byte[]? map, int count)
    {
        var heights = new byte[count];
        for (int i = 0; i < count; i++) heights[i] = map == null ? (byte)255 : map[i * 4];
        return heights;
    }

    private static byte Slope(float slope) => (byte)(128 + MathF.Round(127 * Math.Clamp(slope, -1, 1)));

    /// <summary>
    /// Makes the material from the picture, for those without painted maps: bright texels stand out and dark ones lie deeper, and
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
            material[i * 4] = Slope(depth * alongU);
            material[i * 4 + 1] = Slope(depth * alongV);
            material[i * 4 + 2] = (byte)MathF.Round(255 * smoothness * Math.Clamp(1 + 1.5f * (heights[i] - average), 0.4f, 1));
            material[i * 4 + 3] = (byte)MathF.Round(255 * metal);
        }
        return material;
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
        if (_gpu.SharedTextures.GetValueOrDefault(ColorName) == Texture) _gpu.SharedTextures.Remove(ColorName);
        if (_gpu.SharedTextures.GetValueOrDefault(GlowName) == Glow) _gpu.SharedTextures.Remove(GlowName);
        if (_gpu.SharedTextures.GetValueOrDefault(MaterialName) == Material) _gpu.SharedTextures.Remove(MaterialName);
        if (_gpu.SharedTextures.GetValueOrDefault(HeightName) == Height) _gpu.SharedTextures.Remove(HeightName);
        Texture.Dispose();
        Glow.Dispose();
        Material.Dispose();
        Height.Dispose();
    }
}
