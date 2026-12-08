using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class CloudsTests
{
    [Fact]
    public void RainMakesTheSkyMoreOvercast()
    {
        Assert.Equal(Clouds.ClearCover, Clouds.Cover(0));
        Assert.Equal(Clouds.RainCover, Clouds.Cover(1));
        Assert.InRange(Clouds.Cover(0.5f), Clouds.ClearCover, Clouds.RainCover);
        Assert.Equal(Clouds.RainCover, Clouds.Cover(5));
        Assert.Equal(Clouds.ClearCover, Clouds.Cover(-1));
    }

    [Fact]
    public void OffsetDriftsWithTheWindAndStaysSmall()
    {
        Assert.Equal(System.Numerics.Vector2.Zero, Clouds.Offset(0));
        var later = Clouds.Offset(100);
        Assert.Equal(Clouds.Wind.X * 100, later.X, 4);
        Assert.Equal(Clouds.Wind.Y * 100, later.Y, 4);
        var veryLate = Clouds.Offset(1e12);
        Assert.InRange(veryLate.X, 0, 1000);
        Assert.InRange(veryLate.Y, 0, 1000);
    }
}
