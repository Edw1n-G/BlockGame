using System.Numerics;

namespace EdwinCraft.Graphics;

/// <summary>
/// The viewing camera's position split into a whole-block part and a fraction in [0, 1), for camera-relative rendering.
/// </summary>
/// <remarks>
/// World state (chunk coordinates, player positions) stays absolute, so nothing shifts when the camera moves and
/// several players can share one world. Only drawing is relative: chunk origins are whole blocks, so
/// <c>origin - Block</c> is exact integer math in shader.vert and float precision depends on the distance to the
/// camera, not on the distance to the world origin.
/// </remarks>
public readonly record struct CameraOrigin(int X, int Y, int Z, Vector3 Fraction)
{
    /// <summary>Splits <paramref name="position"/>; the fraction is exact because it is the difference of two nearby floats.</summary>
    public static CameraOrigin From(Vector3 position)
    {
        float fx = MathF.Floor(position.X), fy = MathF.Floor(position.Y), fz = MathF.Floor(position.Z);
        return new((int)fx, (int)fy, (int)fz, new Vector3(position.X - fx, position.Y - fy, position.Z - fz));
    }

    /// <summary>The camera position this origin was split from.</summary>
    public Vector3 Position => new Vector3(X, Y, Z) + Fraction;

    /// <summary>
    /// Camera-relative position of a point given as a whole-block <paramref name="origin"/> plus a small
    /// <paramref name="offset"/>; the CPU twin of the terrain vertex shader.
    /// </summary>
    public Vector3 Relative(int originX, int originY, int originZ, Vector3 offset) =>
        new Vector3(originX - X, originY - Y, originZ - Z) - Fraction + offset;

    /// <summary>Camera-relative position of an arbitrary world position (overlays: outlines, particles, rain, player).</summary>
    public Vector3 Relative(Vector3 world)
    {
        float fx = MathF.Floor(world.X), fy = MathF.Floor(world.Y), fz = MathF.Floor(world.Z);
        return Relative((int)fx, (int)fy, (int)fz, new Vector3(world.X - fx, world.Y - fy, world.Z - fz));
    }
}
