using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>Horizontal directions in degrees: 0 is north (-Z), 90 is east (+X), as on the minimap.</summary>
public static class Directions
{
    /// <summary>The direction a horizontal vector points to, in [0, 360).</summary>
    public static float Of(float x, float z)
    {
        float degrees = MathF.Atan2(x, -z) * 180 / MathF.PI;
        return degrees < 0 ? degrees + 360 : degrees;
    }

    /// <summary>How far to turn from one direction to another: negative to the left, in [-180, 180).</summary>
    public static float Turn(float from, float to)
    {
        float turn = (to - from) % 360;
        return turn < -180 ? turn + 360 : turn >= 180 ? turn - 360 : turn;
    }

    /// <summary>The way to a point, the short way round in a wrap-around world; Y is the height difference.</summary>
    public static Vector3 Way(Vector3 from, Vector3 to) => WorldWrap.NearestImage(to, from) - from;

    /// <summary>The nearest of the eight compass points, 0 = north, 1 = north-east and so on.</summary>
    public static int Point(float degrees) => (int)MathF.Round(degrees / 45) & 7;
}
