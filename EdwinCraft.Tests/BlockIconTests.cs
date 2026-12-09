using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Tests;

public class BlockIconTests
{
    private static RgbaImage Solid(byte r, byte g, byte b, byte a = 255, int size = 4)
    {
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = r; pixels[i + 1] = g; pixels[i + 2] = b; pixels[i + 3] = a; }
        return new RgbaImage(size, size, pixels);
    }

    private static (byte R, byte G, byte B, byte A) Pixel(RgbaImage image, int x, int y) => image.At(x, y);

    [Fact]
    public void EachFaceLandsInItsRegionWithItsShade()
    {
        var icon = BlockIcon.Render(40, Solid(200, 0, 0), Solid(0, 200, 0), Solid(0, 0, 200));
        Assert.Equal((200, 0, 0, 255), ToInts(Pixel(icon, 20, 10)));                      // top centre
        Assert.Equal((0, 170, 0, 255), ToInts(Pixel(icon, 10, 25)));                      // front face, 0.85
        Assert.Equal((0, 0, 140, 255), ToInts(Pixel(icon, 30, 25)));                      // right face, 0.7
    }

    [Fact]
    public void CornersOutsideTheCubeAreTransparent()
    {
        var icon = BlockIcon.Render(40, Solid(255, 255, 255), Solid(255, 255, 255), Solid(255, 255, 255));
        Assert.Equal(0, Pixel(icon, 0, 0).A);
        Assert.Equal(0, Pixel(icon, 39, 0).A);
        Assert.Equal(0, Pixel(icon, 0, 39).A);
        Assert.Equal(0, Pixel(icon, 39, 39).A);
    }

    [Fact]
    public void SideTexturesKeepTheirTopRowAtTheTop()
    {
        // Top half of the side texture red, bottom half blue: like grass over dirt.
        var side = Solid(0, 0, 255);
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 4; x++) { int i = (y * 4 + x) * 4; side.Pixels[i] = 255; side.Pixels[i + 2] = 0; }
        var icon = BlockIcon.Render(40, Solid(0, 0, 0), side, side, samples: 1);
        Assert.True(Pixel(icon, 5, 15).R > 0);   // just below the left face's top edge
        Assert.True(Pixel(icon, 5, 28).B > 0);   // near the left face's bottom edge
    }

    [Fact]
    public void TranslucentTexturesStayTranslucent()
    {
        var water = Solid(40, 80, 200, 128);
        var icon = BlockIcon.Render(40, water, water, water);
        var p = Pixel(icon, 20, 10);
        Assert.InRange(p.A, 120, 136);
        Assert.Equal(40, p.R);
    }

    private static (int, int, int, int) ToInts((byte R, byte G, byte B, byte A) p) => (p.R, p.G, p.B, p.A);
}
