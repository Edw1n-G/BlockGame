using System.Numerics;

namespace EdwinCraft.Core.Giants;

/// <summary>A line with a thickness: the shape giants have for blocks, players and hits.</summary>
public readonly record struct Capsule(Vector3 From, Vector3 To, float Radius)
{
    public Vector3 Closest(Vector3 point)
    {
        var way = To - From;
        float length = way.LengthSquared();
        return length < 1e-8f ? From : From + way * Math.Clamp(Vector3.Dot(point - From, way) / length, 0, 1);
    }

    /// <summary>Whether it reaches into the block cell at x, y, z.</summary>
    public bool Touches(int x, int y, int z)
    {
        var low = new Vector3(x, y, z);
        // Going back and forth between the line and the box comes to the nearest pair; three rounds are exact enough for whole blocks.
        var on = Closest(low + new Vector3(0.5f));
        var inBox = on;
        for (int i = 0; i < 3; i++)
        {
            inBox = Vector3.Clamp(on, low, low + Vector3.One);
            on = Closest(inBox);
        }
        return Vector3.DistanceSquared(on, inBox) < Radius * Radius;
    }

    /// <summary>The nearest points of this line and the one from <paramref name="a"/> to <paramref name="b"/>.</summary>
    public (Vector3 Here, Vector3 There) Nearest(Vector3 a, Vector3 b)
    {
        Vector3 u = To - From, v = b - a, w = From - a;
        float uu = u.LengthSquared(), vv = v.LengthSquared(), uv = Vector3.Dot(u, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
        float d = uu * vv - uv * uv;
        float s = d < 1e-6f ? 0 : Math.Clamp((uv * vw - vv * uw) / d, 0, 1);
        float t = vv < 1e-8f ? 0 : Math.Clamp((uv * s + vw) / vv, 0, 1);
        s = uu < 1e-8f ? 0 : Math.Clamp((uv * t - uw) / uu, 0, 1);
        return (From + u * s, a + v * t);
    }

    /// <summary>Distance at which a ray (unit <paramref name="direction"/>) gets into it, or null.</summary>
    public float? Raycast(Vector3 origin, Vector3 direction, float limit)
    {
        var (here, there) = Nearest(origin, origin + direction * limit);
        float off = Vector3.DistanceSquared(here, there), radius = Radius * Radius;
        if (off >= radius) return null;
        // Back from the nearest point to the surface. For a ray along the capsule that is a little short, which nobody notices.
        return MathF.Max(0, Vector3.Distance(origin, there) - MathF.Sqrt(radius - off));
    }
}
