using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class FirefliesTests
{
    // Flat grass at y = 0, air above.
    private static bool Grass(int x, int y, int z) => y == 0;
    private static bool Air(int x, int y, int z) => y > 0;
    private static bool NoGrass(int x, int y, int z) => false;

    private static Fireflies Run(float night, float rain, float seconds = 5, Func<int, int, int, bool>? grass = null)
    {
        var flies = new Fireflies();
        for (float t = 0; t < seconds; t += 0.05f)
            flies.Update(0.05f, new Vector3(0, 2, 0), night, rain, grass ?? Grass, Air);
        return flies;
    }

    [Fact]
    public void NoFliesByDayManyAtNight()
    {
        Assert.Equal(0, Run(night: 0, rain: 0).Count);
        Assert.Equal(Fireflies.MaxFlies, Run(night: 1, rain: 0).Count);
        Assert.Equal(0, Run(night: 1, rain: 1).Count);
        Assert.Equal(Fireflies.MaxFlies / 2, Fireflies.Target(0.5f, 0));
    }

    [Fact]
    public void FliesHoverLowAboveGrassNearTheCamera()
    {
        var flies = Run(night: 1, rain: 0, seconds: 8);
        foreach (var fly in flies.Flies)
        {
            Assert.InRange(fly.Position.Y, 1.15f, 3.65f); // 0.6-2.2 above the grass top, ±0.4 hover
            Assert.InRange(MathF.Abs(fly.Position.X), 0, Fireflies.Radius + 2);
            Assert.InRange(MathF.Abs(fly.Position.Z), 0, Fireflies.Radius + 2);
            Assert.InRange(fly.Glow, 0f, 1f);
        }
        Assert.Contains(flies.Flies.ToArray(), f => f.Glow > 0.5f);
    }

    [Fact]
    public void NoGrassNoFlies() => Assert.Equal(0, Run(night: 1, rain: 0, grass: NoGrass).Count);

    [Fact]
    public void AtDawnFliesFadeOutInsteadOfVanishing()
    {
        var flies = Run(night: 1, rain: 0, seconds: 6);
        flies.Update(0.05f, new Vector3(0, 2, 0), 0, 0, Grass, Air);
        Assert.Equal(Fireflies.MaxFlies, flies.Count);
        for (float t = 0; t < 2.5f; t += 0.05f) flies.Update(0.05f, new Vector3(0, 2, 0), 0, 0, Grass, Air);
        Assert.Equal(0, flies.Count);
    }

    [Fact]
    public void FliesLeftFarBehindAreDropped()
    {
        var flies = Run(night: 1, rain: 0);
        flies.Update(0.05f, new Vector3(500, 2, 0), 0, 0, Grass, Air);
        Assert.Equal(0, flies.Count);
    }
}
