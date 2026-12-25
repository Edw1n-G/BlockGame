using System.Numerics;

namespace EdwinCraft.Core.Vegetation.Growth;

/// <summary>
/// Arithmetic that gives the same bits on every machine. A growing tree decides by thresholds, so a last digit that
/// differs would become a different branch some seasons later, and players on one server would see different trees.
/// Only + - * / and square roots are exact everywhere: <see cref="MathF"/>'s sine and power come from the platform's
/// library, and <see cref="Vector3.Cross"/> or <see cref="Vector3.Dot"/> may use other instructions on another processor.
/// </summary>
internal static class SteadyMath
{
    /// <summary>Sine and cosine of an angle in full turns.</summary>
    public static (float Sin, float Cos) SinCosTurns(double turns)
    {
        turns -= Math.Floor(turns);
        int quarter = (int)(turns * 4 + 0.5);
        double x = (turns - quarter * 0.25) * (2 * Math.PI), x2 = x * x; // Within an eighth of a turn.
        double sin = x * (1 - x2 / 6 * (1 - x2 / 20 * (1 - x2 / 42 * (1 - x2 / 72))));
        double cos = 1 - x2 / 2 * (1 - x2 / 12 * (1 - x2 / 30 * (1 - x2 / 56 * (1 - x2 / 90))));
        return (quarter & 3) switch
        {
            0 => ((float)sin, (float)cos),
            1 => ((float)cos, (float)-sin),
            2 => ((float)-sin, (float)-cos),
            _ => ((float)-cos, (float)sin)
        };
    }

    public static float Length(Vector3 v)
    {
        float xx = v.X * v.X, yy = v.Y * v.Y, zz = v.Z * v.Z;
        float sum = xx + yy;
        sum += zz;
        return MathF.Sqrt(sum);
    }

    /// <summary>The direction of <paramref name="v"/>; up when it has none.</summary>
    public static Vector3 Direction(Vector3 v)
    {
        float length = Length(v);
        return length > 1e-6f ? new Vector3(v.X / length, v.Y / length, v.Z / length) : Vector3.UnitY;
    }

    /// <summary>Turns <paramref name="axis"/> by <paramref name="degrees"/> toward the side <paramref name="aroundTurns"/> around it.</summary>
    public static Vector3 Tilt(Vector3 axis, double aroundTurns, float degrees)
    {
        // Two directions across the axis.
        var side = Direction(MathF.Abs(axis.Y) < 0.9f ? new Vector3(axis.Z, 0, -axis.X) : new Vector3(0, -axis.Z, axis.Y));
        float ox = axis.Y * side.Z, oy = axis.Z * side.X, oz = axis.X * side.Y;
        ox -= axis.Z * side.Y; oy -= axis.X * side.Z; oz -= axis.Y * side.X;
        var (sa, ca) = SinCosTurns(aroundTurns);
        var (s, c) = SinCosTurns(degrees / 360.0);
        return Direction(new Vector3(Along(axis.X, side.X, ox), Along(axis.Y, side.Y, oy), Along(axis.Z, side.Z, oz)));

        float Along(float a, float b, float o)
        {
            float across = b * ca;
            across += o * sa;
            float result = a * c;
            result += across * s;
            return result;
        }
    }
}
