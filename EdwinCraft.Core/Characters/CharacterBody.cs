using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// How much room a character takes, from the <c>"body"</c> block of its file (see docs/characters.md). The physics box is
/// <paramref name="Width"/> wide and <paramref name="Height"/> high and does not turn, so it cannot be as long as a cow;
/// <paramref name="Front"/> and <paramref name="Back"/> say how far nose and tail reach from the feet's centre.
/// </summary>
public sealed record CharacterBody(float Width, float Height, float Front, float Back)
{
    public static readonly CharacterBody Person = new(PlayerBody.HalfWidth * 2, PlayerBody.Height, PlayerBody.HalfWidth, PlayerBody.HalfWidth);

    /// <summary>
    /// Distance at which a ray hits the body standing at <paramref name="feet"/> and facing <paramref name="yaw"/>, grown by
    /// <paramref name="margin"/>; null when it misses or is farther than <paramref name="limit"/>.
    /// </summary>
    public float? Raycast(Vector3 origin, Vector3 direction, Vector3 feet, float yaw, float limit, float margin)
    {
        // In the body's own frame: X to its left, Z forward.
        var (sin, cos) = MathF.SinCos(yaw);
        Vector3 Turned(Vector3 v) => new(v.X * cos - v.Z * sin, v.Y, v.X * sin + v.Z * cos);
        Vector3 o = Turned(origin - feet), d = Turned(direction);
        var min = new Vector3(-Width / 2 - margin, 0, -Back - margin);
        var max = new Vector3(Width / 2 + margin, Height + margin, Front + margin);
        float near = 0, far = limit;
        for (int axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(d[axis]) < 1e-8f)
            {
                if (o[axis] < min[axis] || o[axis] > max[axis]) return null;
                continue;
            }
            float a = (min[axis] - o[axis]) / d[axis], b = (max[axis] - o[axis]) / d[axis];
            near = MathF.Max(near, MathF.Min(a, b));
            far = MathF.Min(far, MathF.Max(a, b));
            if (near > far) return null;
        }
        return near;
    }
}
