using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>
/// Draws <see cref="FishSchools"/>. From above the water they show through the gaps of its screen-door pattern, like
/// the sea bed; with see-through water off they are hidden.
/// </summary>
public sealed class FishPass(Gpu gpu, FishSchools schools) : IRenderPass
{
    private readonly FlatTriangles _triangles = new(gpu, FishSchools.MaxFish * FishShape.Vertices);
    public int Order => PassOrder.Fish;

    public void Draw(in FrameContext frame)
    {
        Span<Vector3> corners = stackalloc Vector3[FishShape.Vertices];
        Span<Vector3> colors = stackalloc Vector3[FishShape.Vertices];
        foreach (ref readonly var fish in schools.Fishes)
        {
            if (fish.Scale <= 0) continue;
            FishShape.Pose(fish, corners, colors);
            _triangles.Add(frame.Origin.Relative(fish.Position), corners, colors);
        }
        _triangles.Draw(frame);
    }

    public void Dispose() => _triangles.Dispose();
}
