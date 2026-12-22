using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class BirdFlocksTests
{
    private const float Step = 1 / 30f;
    private static readonly Vector3 Viewer = new(0, 12, 0);

    private static void Run(BirdFlocks flocks, float seconds, bool flying = true, Func<int, int, int, int?>? ground = null, Action? each = null)
    {
        for (float t = 0; t < seconds; t += Step)
        {
            flocks.Update(Step, Viewer, flying, ground ?? ((_, _, _) => 10), (_, _, _) => false);
            each?.Invoke();
        }
    }

    [Fact]
    public void FlocksComeOneByOne_NearTheViewer_AndGoAgain()
    {
        var flocks = new BirdFlocks(3);
        int most = 0;
        float nearest = float.MaxValue, farthest = 0;
        Run(flocks, 600, each: () =>
        {
            most = Math.Max(most, flocks.FlockCount);
            foreach (var bird in flocks.Birds)
            {
                float distance = new Vector2(bird.Position.X, bird.Position.Z).Length();
                nearest = Math.Min(nearest, distance);
                farthest = Math.Max(farthest, distance);
                Assert.InRange(bird.Scale, 0, 1);
            }
        });
        Assert.InRange(most, 1, BirdFlocks.MaxFlocks);
        Assert.InRange(nearest, 0, 60);
        Assert.InRange(farthest, BirdFlocks.LeaveDistance - 5, BirdFlocks.LeaveDistance + 70);
    }

    [Fact]
    public void NoFlockStartsAtNightOrInRain_AndFlyingOnesFadeOut()
    {
        Assert.True(BirdFlocks.FlyingWeather(1, 0));
        Assert.False(BirdFlocks.FlyingWeather(0.2f, 0));
        Assert.False(BirdFlocks.FlyingWeather(1, 0.8f));
        var flocks = new BirdFlocks(3);
        Run(flocks, 120, flying: false);
        Assert.Equal(0, flocks.Count);
        Run(flocks, 15);
        Assert.True(flocks.Count >= 4);
        Run(flocks, BirdFlocks.FadeSeconds / 2, flying: false);
        Assert.All(flocks.Birds.ToArray(), b => Assert.InRange(b.Scale, 0.3f, 0.7f));
        Run(flocks, BirdFlocks.FadeSeconds, flying: false);
        Assert.Equal(0, flocks.Count);
    }

    [Fact]
    public void BirdsStayApartInTheirFlock_AndMoveSmoothly()
    {
        var flocks = new BirdFlocks(5);
        Run(flocks, 12);
        int count = flocks.Count;
        Assert.True(count > 0);
        for (int step = 0; step < 100; step++)
        {
            var before = flocks.Birds.ToArray();
            Run(flocks, Step);
            var now = flocks.Birds;
            if (now.Length != before.Length) break;
            for (int i = 0; i < now.Length; i++)
            {
                Assert.InRange((now[i].Position - before[i].Position).Length() / Step, 3, 20);
                for (int j = 0; j < i; j++) Assert.True((now[i].Position - now[j].Position).Length() > 0.5f);
            }
        }
    }

    [Fact]
    public void FlocksClimbOverHills()
    {
        // A ridge 50 blocks high with slopes of 45 degrees around the viewer.
        int Height(int x, int z) => 10 + Math.Max(0, 50 - (int)MathF.Sqrt(x * x + z * z));
        for (int seed = 0; seed < 8; seed++)
        {
            float lowest = float.MaxValue;
            var flocks = new BirdFlocks(seed);
            Run(flocks, 200, ground: (x, _, z) => Height(x, z), each: () =>
            {
                foreach (var b in flocks.Birds) lowest = Math.Min(lowest, b.Position.Y - Height((int)b.Position.X, (int)b.Position.Z));
            });
            Assert.True(lowest > 1, $"seed {seed}: {lowest} above the ground");
        }
    }

    [Fact]
    public void AWrapMovesTheWholeFlock()
    {
        var flocks = new BirdFlocks(3);
        Run(flocks, 15);
        var before = flocks.Birds.ToArray();
        flocks.Shift(new Vector3(1000, 0, -500));
        for (int i = 0; i < before.Length; i++) Assert.Equal(before[i].Position + new Vector3(1000, 0, -500), flocks.Birds[i].Position);
    }

    [Theory]
    [InlineData(30, 10)]  // down to the surface
    [InlineData(4, 10)]   // up out of the ground
    [InlineData(300, null)]
    public void GroundIsFoundUpAndDown(int from, int? expected) =>
        Assert.Equal(expected, BirdFlocks.FindGround(0, from, 0, (_, y, _) => y <= 10));

    [Fact]
    public void WingsBeatOnBothSidesAlike_AndAGlidingBirdHoldsThemStill()
    {
        static Vector3[] Pose(float phase, float beat)
        {
            var corners = new Vector3[BirdShape.Vertices];
            BirdShape.Pose(new BirdFlocks.Bird { Velocity = new Vector3(9, 0, 0), WingPhase = phase, Beat = beat, Scale = 1 }, corners, new Vector3[BirdShape.Vertices]);
            return corners;
        }
        var up = Pose(MathF.PI / 2, 1);
        Assert.Equal(up.Max(c => c.Z), -up.Min(c => c.Z), 4);
        Assert.InRange(Pose(0, 0).Max(c => c.Z), 1.2f, BirdShape.HalfSpan + 0.1f);
        Assert.True(up.Max(c => c.Y) > Pose(-MathF.PI / 2, 1).Max(c => c.Y) + 0.3f);
        Assert.Equal(Pose(1, 0), Pose(2, 0));
        Assert.All(up, c => Assert.True(float.IsFinite(c.X + c.Y + c.Z)));
    }
}
