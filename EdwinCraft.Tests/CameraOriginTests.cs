using System.Numerics;
using EdwinCraft.Graphics;
using Xunit;

namespace EdwinCraft.Tests;

public class CameraOriginTests
{
    [Theory]
    [InlineData(0.25f, 70.5f, -3.75f)]
    [InlineData(-0.5f, -64f, 15.999f)]
    [InlineData(400000.25f, 120.5f, -400000.75f)]
    public void SplitIsWholeBlocksPlusFractionInUnitRange(float x, float y, float z)
    {
        var origin = CameraOrigin.From(new Vector3(x, y, z));
        Assert.Equal(new Vector3(x, y, z), origin.Position);
        Assert.InRange(origin.Fraction.X, 0f, 0.99999f);
        Assert.InRange(origin.Fraction.Y, 0f, 0.99999f);
        Assert.InRange(origin.Fraction.Z, 0f, 0.99999f);
        Assert.Equal((int)MathF.Floor(x), origin.X);
        Assert.Equal((int)MathF.Floor(z), origin.Z);
    }

    [Fact]
    public void FarFromTheWorldOriginNearbyCornersKeepFullPrecision()
    {
        // At x = 500000 a float steps by 1/32 block, so absolute world positions cannot hold the camera's
        // 1/1024 offset. Relative to the camera's block it is exact.
        var camera = new CameraOrigin(500000, 64, -500000, new Vector3(1f / 1024, 0.5f, 0.75f));
        var corner = camera.Relative(500016, 64, -500000, new Vector3(1, 0, 0));
        Assert.Equal(new Vector3(17 - 1f / 1024, -0.5f, -0.75f), corner);
    }

    [Fact]
    public void RelativeWorldPositionMatchesTheSubtractionNearTheOrigin()
    {
        var camera = CameraOrigin.From(new Vector3(10.25f, 70.5f, -3.75f));
        var relative = camera.Relative(new Vector3(12.5f, 69f, -1f));
        Assert.Equal(new Vector3(2.25f, -1.5f, 2.75f), relative);
    }
}
