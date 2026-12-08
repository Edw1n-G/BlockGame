using System.Numerics;
using EdwinCraft.States;

namespace EdwinCraft.Tests;

public class ThirdPersonTests
{
    [Fact]
    public void CameraGoesTheFullDistanceInOpenAir()
    {
        float distance = Game.ThirdPersonDistanceFor(new Vector3(0.5f, 10.5f, 0.5f), Vector3.UnitZ, (_, _, _) => false);
        Assert.Equal(Game.ThirdPersonDistance, distance, 3);
    }

    [Fact]
    public void CameraStopsInFrontOfAWallBehindThePlayer()
    {
        // A wall at z = 2: the camera keeps 0.3 blocks clear of it.
        float distance = Game.ThirdPersonDistanceFor(new Vector3(0.5f, 10.5f, 0.5f), Vector3.UnitZ, (_, _, z) => z >= 2);
        Assert.InRange(distance, 1.0f, 1.2f + 1e-3f);
        Assert.True(0.5f + distance + 0.3f < 2f);
        Assert.Equal(0, Game.ThirdPersonDistanceFor(new Vector3(0.5f, 10.5f, 0.5f), Vector3.UnitZ, (_, _, _) => true));
    }
}
