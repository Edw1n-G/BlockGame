using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Tests;

public class PlayerBodyTests
{
    private const float Tick = 1f / 60;

    // Flat floor: every cell with y < 0 is solid, plus any extra cells.
    private static Func<int, int, int, bool> Floor(params (int X, int Y, int Z)[] extra) =>
        (x, y, z) => y < 0 || extra.Contains((x, y, z));

    private static void Run(PlayerBody body, float seconds, Vector2 velocity = default, bool jump = false)
    {
        for (float t = 0; t < seconds; t += Tick) body.Step(Tick, velocity, jump);
    }

    [Fact]
    public void FallsAndLandsExactlyOnTheFloor()
    {
        var body = new PlayerBody(new Vector3(0.5f, 10, 0.5f), Floor());
        Run(body, 3);
        Assert.True(body.OnGround);
        Assert.Equal(0, body.Position.Y, 4);
        Assert.Equal(0, body.VerticalVelocity);
        Assert.Equal(PlayerBody.EyeHeight, body.EyePosition.Y, 4);
    }

    [Fact]
    public void WalkingClimbsOneBlockLedgesButNotTwo()
    {
        var ledge = Enumerable.Range(-5, 11).SelectMany(z => Enumerable.Range(3, 10).Select(x => (x, 0, z))).ToArray();
        var body = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor(ledge));
        Run(body, 0.2f);
        Run(body, 2, new Vector2(4, 0));
        Assert.True(body.Position.X > 5, $"Expected to walk onto the ledge, stopped at {body.Position.X}.");
        Assert.Equal(1, body.Position.Y, 4);
        Assert.True(body.OnGround);

        // A ceiling right above the ledge leaves no headroom, so the step is refused.
        var low = ledge.Concat(Enumerable.Range(-5, 11).SelectMany(z => Enumerable.Range(0, 13).Select(x => (x, 2, z)))).ToArray();
        var blocked = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor(low));
        Run(blocked, 0.2f);
        Run(blocked, 2, new Vector2(4, 0));
        Assert.Equal(3 - PlayerBody.HalfWidth, blocked.Position.X, 3);
    }

    [Fact]
    public void SteppingUpEasesTheViewInsteadOfSnapping()
    {
        var ledge = Enumerable.Range(-5, 11).SelectMany(z => Enumerable.Range(3, 10).Select(x => (x, 0, z))).ToArray();
        var body = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor(ledge));
        Run(body, 0.2f);
        Assert.Equal(0, body.StepLag);
        float lastView = body.SmoothedEyePosition.Y;
        bool stepped = false;
        for (int i = 0; i < 120 && !stepped; i++)
        {
            body.Step(Tick, new Vector2(4, 0), false);
            stepped = body.Position.Y > 0.5f;
        }
        Assert.True(stepped);
        // The feet are on the ledge at once, the view starts close to where it was.
        Assert.Equal(1, body.Position.Y, 4);
        Assert.True(body.SmoothedEyePosition.Y - lastView < 0.2f, $"View jumped by {body.SmoothedEyePosition.Y - lastView}.");

        // It rises every tick without overshooting and settles within a quarter second.
        lastView = body.SmoothedEyePosition.Y;
        for (int i = 0; i < 15; i++)
        {
            body.Step(Tick, new Vector2(4, 0), false);
            Assert.True(body.SmoothedEyePosition.Y >= lastView);
            Assert.True(body.SmoothedEyePosition.Y <= body.EyePosition.Y + 1e-5f);
            lastView = body.SmoothedEyePosition.Y;
        }
        Assert.Equal(0, body.StepLag);
        Assert.Equal(body.EyePosition.Y, body.SmoothedEyePosition.Y, 5);
    }

    [Fact]
    public void AirborneBodiesDoNotStepUp()
    {
        var ledge = Enumerable.Range(-5, 11).SelectMany(z => Enumerable.Range(3, 10).Select(x => (x, 3, z))).ToArray();
        var body = new PlayerBody(new Vector3(0.5f, 3, 0.5f), Floor(ledge));
        body.Step(Tick, new Vector2(240, 0), false);
        Assert.False(body.OnGround);
        Assert.True(body.Position.X <= 3 - PlayerBody.HalfWidth + 1e-3f);
    }

    [Fact]
    public void SneakingStopsAtEdgesButWalkingFallsOff()
    {
        // A 3x3 platform at y 10 with nothing around it.
        var platform = Enumerable.Range(0, 3).SelectMany(x => Enumerable.Range(0, 3).Select(z => (x, 9, z))).ToArray();
        Func<int, int, int, bool> world = (x, y, z) => platform.Contains((x, y, z));
        var sneaker = new PlayerBody(new Vector3(1.5f, 10, 1.5f), world);
        Run(sneaker, 0.2f);
        Assert.True(sneaker.OnGround);
        for (float t = 0; t < 2; t += Tick) sneaker.Step(Tick, new Vector2(4, 1), false, sneak: true);
        Assert.Equal(10, sneaker.Position.Y, 4);
        Assert.True(sneaker.Position.X > 3, $"Expected to lean over the edge, at {sneaker.Position.X}.");
        Assert.True(sneaker.Position.X < 3 + PlayerBody.HalfWidth);

        var walker = new PlayerBody(new Vector3(1.5f, 10, 1.5f), world);
        Run(walker, 0.2f);
        Run(walker, 2, new Vector2(4, 0));
        Assert.True(walker.Position.Y < 9);
    }

    [Fact]
    public void WallsStopHorizontalMovementButSlidingContinues()
    {
        var wall = Enumerable.Range(-5, 11).SelectMany(z => new[] { (3, 0, z), (3, 1, z) }).ToArray();
        var body = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor(wall));
        Run(body, 2, new Vector2(4, 1));
        Assert.Equal(3 - PlayerBody.HalfWidth, body.Position.X, 3);
        Assert.True(body.Position.Z > 2.4f);
    }

    [Fact]
    public void JumpingClimbsOneBlockButNotTwo()
    {
        var step = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor((2, 0, 0)));
        Run(step, 1.5f, new Vector2(3, 0), jump: true);
        Assert.True(step.Position.X > 2, $"x={step.Position.X}");

        var wall = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor((2, 0, 0), (2, 1, 0)));
        Run(wall, 1.5f, new Vector2(3, 0), jump: true);
        Assert.Equal(2 - PlayerBody.HalfWidth, wall.Position.X, 3);
    }

    [Fact]
    public void CeilingStopsTheJump()
    {
        var body = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor((0, 2, 0)));
        Run(body, Tick * 2);
        body.Step(Tick, default, jump: true);
        Run(body, 0.3f);
        Assert.True(body.Position.Y + PlayerBody.Height <= 2.0001f);
    }

    [Fact]
    public void BodyInsideSolidCellsCanMoveOut()
    {
        // Spawned inside an unloaded (solid) region except for open air to the east.
        var body = new PlayerBody(new Vector3(0.5f, 0.5f, 0.5f), (x, y, z) => x <= 0);
        Run(body, 0.5f, new Vector2(4, 0));
        Assert.True(body.Position.X > 1.5f);
    }

    [Fact]
    public void LongFramesAndTerminalSpeedDoNotTunnel()
    {
        var body = new PlayerBody(new Vector3(0.5f, 500, 0.5f), Floor());
        for (int i = 0; i < 200; i++) body.Step(1f, default, false);
        Assert.Equal(0, body.Position.Y, 4);
        Assert.True(body.OnGround);
    }

    [Fact]
    public void OverlapsReportsCellsInsideTheBody()
    {
        var body = new PlayerBody(new Vector3(0.5f, 0, 0.5f), Floor());
        Assert.True(body.Overlaps(0, 0, 0));
        Assert.True(body.Overlaps(0, 1, 0));
        Assert.False(body.Overlaps(0, 2, 0));
        Assert.False(body.Overlaps(1, 0, 0));
        Assert.False(body.Overlaps(0, -1, 0));
    }

    [Fact]
    public void ACurrentCarriesASwimmer_ButNotOntoTheBank()
    {
        // Water one block deep, a bank at x 6.
        var body = new PlayerBody(new Vector3(0.5f, 0, 0.5f), (x, y, _) => y < 0 || y == 0 && x >= 6, (x, y, _) => y == 0 && x < 6, current: _ => new Vector2(2, 0));
        Run(body, 1);
        Assert.Equal(2.5f, body.Position.X, 1);
        Run(body, 5);
        Assert.Equal(6 - PlayerBody.HalfWidth, body.Position.X, 2);
        Assert.Equal(0, body.Position.Y, 2);
        // Whoever walks climbs out, and dry ground carries nobody.
        Run(body, 1, new Vector2(2, 0));
        Assert.Equal(1, body.Position.Y, 2);
        float x = body.Position.X;
        Run(body, 1);
        Assert.Equal(x, body.Position.X, 3);
    }
}
