using System.Numerics;
using EdwinCraft.Graphics;
using EdwinCraft.Player;

namespace EdwinCraft.Tests;

public class FrustumOutlineTests
{
    [Fact]
    public void CornersLieOnTheCullingFrustumPlanes()
    {
        var camera = new Camera(new Vector3(10, 70, -5));
        camera.Rotate(30, -20);
        float fov = 70, aspect = 16f / 9f, near = 0.1f, far = 200f;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(fov * MathF.PI / 180f, aspect, near, far);
        var frustum = camera.CreateFrustum(camera.GetViewMatrix(), projection);
        var corners = FrustumOutline.Corners(camera.Front, camera.Up, camera.Right, fov, aspect, near, far);

        // Every corner is on (or inside) all six planes and on at least two side planes, i.e. a real corner.
        foreach (var relative in corners)
        {
            var p = camera.Position + relative;
            var planes = new[] { frustum.LeftFace, frustum.RightFace, frustum.TopFace, frustum.BottomFace, frustum.NearFace, frustum.FarFace };
            int onPlanes = 0;
            foreach (var plane in planes)
            {
                float d = plane.GetDistanceToPoint(p);
                Assert.True(d > -0.05f, $"corner {p} outside a plane by {d}");
                if (MathF.Abs(d) < 0.05f) onPlanes++;
            }
            Assert.True(onPlanes >= 3, $"corner {p} touches only {onPlanes} planes");
        }
    }

    [Fact]
    public void FarCornersAreAtTheFarDistanceAlongTheViewDirection()
    {
        var corners = FrustumOutline.Corners(-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, 90, 2, 1, 100);
        Assert.Equal(new Vector3(-200, -100, -100), corners[4]);
        Assert.Equal(new Vector3(200, 100, -100), corners[6]);
        Assert.Equal(new Vector3(-2, 1, -1), corners[3]);
    }
}
