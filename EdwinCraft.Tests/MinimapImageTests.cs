using EdwinCraft.Core.Player;

namespace EdwinCraft.Tests;

public class MinimapImageTests
{
    private const ushort Grass = 1, Stone = 2, Water = 3;

    private static (byte, byte, byte) Color(ushort id) => id switch
    {
        Grass => (0, 200, 0),
        Stone => (100, 100, 100),
        Water => (0, 0, 200),
        _ => (255, 0, 255)
    };

    private static (byte R, byte G, byte B, byte A) Pixel(byte[] image, int size, int x, int z)
    {
        int i = (z * size + x) * 4;
        return (image[i], image[i + 1], image[i + 2], image[i + 3]);
    }

    [Fact]
    public void FlatGroundShowsTheTopBlockColor()
    {
        var image = MinimapImage.Build(8, 0, 0, 20, (x, y, z) => y == 5 ? Grass : y < 5 ? Stone : (ushort)0, Color, Water);
        Assert.Equal((0, 200, 0, 255), ToInts(Pixel(image, 8, 3, 3)));
    }

    [Fact]
    public void UnloadedColumnsAreTransparent()
    {
        var image = MinimapImage.Build(8, 0, 0, 20, (x, y, z) => x < 0 ? Grass : (ushort)0, Color, Water);
        Assert.Equal(255, Pixel(image, 8, 0, 0).A);   // x = -4: loaded
        Assert.Equal(0, Pixel(image, 8, 7, 0).A);     // x = 3: nothing
    }

    [Fact]
    public void RowsRunNorthToSouthAndColumnsWestToEast()
    {
        // Stone only north-west of the centre (x < 0, z < 0).
        var image = MinimapImage.Build(8, 0, 0, 20, (x, y, z) => y == 0 ? (x < 0 && z < 0 ? Stone : Grass) : (ushort)0, Color, Water);
        Assert.Equal(100, Pixel(image, 8, 0, 0).R);
        Assert.Equal(0, Pixel(image, 8, 7, 7).R);
    }

    [Fact]
    public void DeeperWaterIsDarker()
    {
        // Floor slopes down towards +x under water whose surface is at y = 0.
        ushort Block(int x, int y, int z) => y > 0 ? (ushort)0 : y > -1 - (x + 4) ? Water : Stone;
        var image = MinimapImage.Build(8, 0, 0, 10, Block, Color, Water);
        var shallow = Pixel(image, 8, 0, 4);
        var deep = Pixel(image, 8, 7, 4);
        Assert.True(deep.B < shallow.B, $"{deep} vs {shallow}");
    }

    [Fact]
    public void SlopesGetReliefShading()
    {
        // Ground rises towards the south (+z): each row is one block higher than the row north of it.
        var image = MinimapImage.Build(8, 0, 0, 20, (x, y, z) => y <= z ? Grass : (ushort)0, Color, Water);
        Assert.True(Pixel(image, 8, 3, 3).G > 200);
    }

    private static (int, int, int, int) ToInts((byte R, byte G, byte B, byte A) p) => (p.R, p.G, p.B, p.A);
}
