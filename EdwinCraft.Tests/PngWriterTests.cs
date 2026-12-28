using EdwinCraft.Core.Common;
using StbImageSharp;

namespace EdwinCraft.Tests;

public class PngWriterTests
{
    [Fact]
    public void EncodedImagesDecodeToTheSamePixels()
    {
        const int width = 5, height = 3;
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i++) rgba[i] = (byte)(i * 37 + 11);
        byte[] png = PngWriter.Encode(rgba, width, height);
        var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        Assert.Equal(rgba, image.Data);
    }

    [Fact]
    public void TooFewPixelsAreRefused()
    {
        Assert.Throws<ArgumentException>(() => PngWriter.Encode(new byte[3], 1, 1));
    }
}
