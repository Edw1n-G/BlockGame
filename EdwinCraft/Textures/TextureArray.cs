using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;
using StbImageSharp;

namespace EdwinCraft.Textures;

/// <summary>The block textures as one 2D texture array, one layer each.</summary>
public sealed class TextureArray : IDisposable
{
    /// <summary>Crisp texels at every distance, also seen at a flat angle; no blending between neighboring blocks.</summary>
    private static readonly Sampling Sampling = Sampling.Nearest with { Anisotropy = 16 };

    public GpuTexture Texture { get; }

    /// <summary>Creates a texture array from a nonempty set of equally sized images.</summary>
    public TextureArray(Gpu gpu, IReadOnlyList<string> texturePaths)
    {
        if (texturePaths.Count == 0) throw new ArgumentException("At least one texture is required.", nameof(texturePaths));

        ImageResult first = LoadImage(texturePaths[0]);
        var (width, height) = ((uint)first.Width, (uint)first.Height);
        Texture = new(gpu, Format.R8G8B8A8Unorm, width, height, Sampling, GpuTexture.MipsFor(width, height), layers: (uint)texturePaths.Count);
        for (int i = 0; i < texturePaths.Count; i++)
        {
            ImageResult image = i == 0 ? first : LoadImage(texturePaths[i]);
            if (image.Width != width || image.Height != height)
            {
                Texture.Dispose();
                throw new InvalidDataException(
                    $"Texture size mismatch: '{texturePaths[i]}' is {image.Width}x{image.Height}; expected {width}x{height}.");
            }
            Texture.Write<byte>(FlipRows(image), (uint)i);
        }
        Texture.GenerateMips();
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

    public void Dispose() => Texture.Dispose();
}
