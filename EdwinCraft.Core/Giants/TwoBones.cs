using System.Numerics;

namespace EdwinCraft.Core.Giants;

/// <summary>A limb of two bones that reaches for a point (inverse kinematics).</summary>
public static class TwoBones
{
    /// <summary>Most of its length a limb stretches, so that a knee never looks quite straight.</summary>
    public const float Stretch = 0.995f;

    /// <summary>
    /// Where the joint in the middle lies when the limb goes from <paramref name="start"/> to <paramref name="end"/>, bent
    /// towards <paramref name="bend"/>. An end out of reach is moved within reach.
    /// </summary>
    public static Vector3 Joint(Vector3 start, ref Vector3 end, float upper, float lower, Vector3 bend)
    {
        var way = end - start;
        float distance = way.Length();
        var direction = distance > 1e-5f ? way / distance : -Vector3.UnitY;
        float reach = Math.Clamp(distance, MathF.Abs(upper - lower) * 1.01f + 1e-4f, (upper + lower) * Stretch);
        if (reach != distance) end = start + direction * reach;
        var side = bend - direction * Vector3.Dot(bend, direction);
        if (side.LengthSquared() < 1e-6f) side = Vector3.Cross(direction, MathF.Abs(direction.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        side = Vector3.Normalize(side);
        float along = (upper * upper - lower * lower + reach * reach) / (2 * reach);
        return start + direction * along + side * MathF.Sqrt(MathF.Max(0, upper * upper - along * along));
    }

    /// <summary>The shortest turn from one direction to another.</summary>
    public static Quaternion Turn(Vector3 from, Vector3 to)
    {
        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        float dot = Vector3.Dot(from, to);
        if (dot < -0.9999f)
        {
            var axis = Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + dot));
    }
}
