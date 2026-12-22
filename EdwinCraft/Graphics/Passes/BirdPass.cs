using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>
/// Draws <see cref="BirdFlocks"/> as flat-shaded low-poly birds. The triangles are posed on the CPU and drawn in one
/// call: with at most <see cref="BirdFlocks.MaxBirds"/> birds that is cheaper than culling them one by one.
/// </summary>
public sealed class BirdPass(Gpu gpu, BirdFlocks flocks) : IRenderPass
{
    private readonly FlatTriangles _triangles = new(gpu, BirdFlocks.MaxBirds * BirdShape.Vertices);

    public int Order => PassOrder.Birds;

    public void Draw(in FrameContext frame)
    {
        if (frame.CameraInWater) return;
        Span<Vector3> corners = stackalloc Vector3[BirdShape.Vertices];
        Span<Vector3> colors = stackalloc Vector3[BirdShape.Vertices];
        foreach (ref readonly var bird in flocks.Birds)
        {
            if (bird.Scale <= 0) continue;
            BirdShape.Pose(bird, corners, colors);
            _triangles.Add(frame.Origin.Relative(bird.Position), corners, colors);
        }
        _triangles.Draw(frame);
    }

    public void Dispose() => _triangles.Dispose();
}
