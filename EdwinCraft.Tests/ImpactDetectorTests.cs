using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Tests;

public class ImpactDetectorTests
{
    /// <summary>Drops a body from a height and returns the impacts on the way.</summary>
    private static List<(Impact Kind, float Strength)> Fall(float height, bool water, bool jump = false)
    {
        var body = new PlayerBody(new Vector3(0.5f, height, 0.5f), (_, y, _) => y < (water ? -20 : 0), (_, y, _) => water && y < 0);
        var detector = new ImpactDetector();
        var impacts = new List<(Impact, float)>();
        for (int i = 0; i < 240; i++)
        {
            body.Step(1 / 60f, Vector2.Zero, jump && i == 30);
            var kind = detector.Update(body, out float strength);
            if (kind != Impact.None) impacts.Add((kind, strength));
        }
        return impacts;
    }

    [Fact]
    public void AHardLandingCountsOnce_AndHarderFromHigherUp()
    {
        var low = Assert.Single(Fall(4, water: false));
        var high = Assert.Single(Fall(20, water: false));
        Assert.Equal(Impact.Landing, low.Kind);
        Assert.InRange(low.Strength, 0.01f, 0.9f);
        Assert.Equal(1, high.Strength);
    }

    [Fact]
    public void AJumpOnTheSpotRaisesNothing() => Assert.Empty(Fall(0, water: false, jump: true));

    [Fact]
    public void FallingIntoWaterSplashesOnce()
    {
        var splash = Assert.Single(Fall(5, water: true));
        Assert.Equal(Impact.Splash, splash.Kind);
        Assert.InRange(splash.Strength, 0.2f, 1);
    }

    [Fact]
    public void StartingToWalkInsideWaterOrOnGroundIsNoImpact()
    {
        var detector = new ImpactDetector();
        Assert.Equal(Impact.None, detector.Update(null, out _));
        Assert.Equal(Impact.None, detector.Update(new PlayerBody(Vector3.Zero, (_, _, _) => false, (_, _, _) => true), out _));
    }
}
