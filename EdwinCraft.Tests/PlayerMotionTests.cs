using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using System.Numerics;

namespace EdwinCraft.Tests;

public class PlayerMotionTests
{
    [Theory]
    [InlineData(-90, 0)]
    [InlineData(0, 30)]
    [InlineData(37, -60)]
    [InlineData(200, 89)]
    public void DirectionsMatchTheCameraWithoutPitch(float yaw, float pitch)
    {
        var camera = new Camera(Vector3.Zero);
        camera.Rotate(yaw - camera.Yaw, camera.Pitch - pitch);
        var grounded = Vector3.Normalize(new Vector3(camera.Front.X, 0, camera.Front.Z));
        AssertClose(grounded, PlayerMotion.Forward(camera.Yaw));
        AssertClose(camera.Right, PlayerMotion.Right(camera.Yaw));
    }

    [Fact]
    public void DiagonalWalkingIsNotFaster()
    {
        var straight = PlayerMotion.WalkVelocity(new PlayerCommand(Vector3.UnitZ, 0));
        var diagonal = PlayerMotion.WalkVelocity(new PlayerCommand(new Vector3(1, 0, 1), 0));
        Assert.Equal(PlayerMotion.WalkSpeed, straight.Length(), 4);
        Assert.Equal(PlayerMotion.WalkSpeed, diagonal.Length(), 4);
    }

    [Fact]
    public void SneakBeatsSprintAndFractionScales()
    {
        var sneak = PlayerMotion.WalkVelocity(new PlayerCommand(new Vector3(0, -1, 1), 0, Sprint: true));
        Assert.Equal(PlayerMotion.SneakWalkSpeed, sneak.Length(), 4);
        var sprintHalf = PlayerMotion.WalkVelocity(new PlayerCommand(Vector3.UnitZ, 0, Sprint: true, MovementFraction: 0.5f));
        Assert.Equal(PlayerMotion.SprintWalkSpeed / 2, sprintHalf.Length(), 4);
        Assert.Equal(Vector2.Zero, PlayerMotion.WalkVelocity(new PlayerCommand(Vector3.UnitY, 0)));
    }

    [Fact]
    public void FlightMovesAlongTheViewAndUp()
    {
        var up = PlayerMotion.FlightOffset(new PlayerCommand(Vector3.UnitY, 45), 10, 0.5f);
        AssertClose(new Vector3(0, 5, 0), up);
        var forward = PlayerMotion.FlightOffset(new PlayerCommand(Vector3.UnitZ, 0, Sprint: true), 10, 1);
        AssertClose(new Vector3(10 * PlayerMotion.SprintFlightMultiplier, 0, 0), forward);
        Assert.Equal(Vector3.Zero, PlayerMotion.FlightOffset(new PlayerCommand(Vector3.Zero, 0), 10, 1));
    }

    private static void AssertClose(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");
}
