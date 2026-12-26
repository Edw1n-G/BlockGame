using System.Runtime.Intrinsics;
using static EdwinCraft.Core.Terrain.Generation.Noise.NoiseMath;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>FastNoise2's "Simplex".</summary>
internal sealed class SimplexNoise(float featureScale, int seedOffset, float min, float max)
{
    private const float Bounding = 0.030586399137973785400390625f;
    private readonly float _frequency = 1f / featureScale;
    private readonly OutputRange _range = new(min, max, -Bounding, Bounding);

    public OutputRange Range => _range;

    public Vector256<float> At(Vector256<float> x, Vector256<float> y, Vector256<float> z, int seed)
    {
        var f = Vector256.Create(_frequency);
        (x, y, z) = (x * f, y * f, z * f);
        // Into a space where the tetrahedra fill cubes.
        var skew = Vector256.Create(1f / 3) * (x + y + z);
        (x, y, z) = (x + skew, y + skew, z + skew);
        Vector256<float> bx = Vector256.Floor(x), by = Vector256.Floor(y), bz = Vector256.Floor(z);
        (x, y, z) = (x - bx, y - by, z - bz);
        Vector256<int> cx = Vector256.ConvertToInt32(bx) * Vector256.Create(PrimeX), cy = Vector256.ConvertToInt32(by) * Vector256.Create(PrimeY),
            cz = Vector256.ConvertToInt32(bz) * Vector256.Create(PrimeZ) ;

        // The order of the three parts says which of the cube's six tetrahedra the position is in.
        var xy = Vector256.GreaterThanOrEqual(x, y);
        var yz = Vector256.GreaterThanOrEqual(y, z);
        var xz = Vector256.GreaterThanOrEqual(x, z);
        var back = Vector256.Create(-0.5f) * (x + y + z);
        (x, y, z) = (x + back, y + back, z + back);

        // Its corners: 0, one step along the longest part, all but the shortest, and 1.
        Vector256<float> x1 = xy & xz, y1 = Vector256.AndNot(yz, xy), z1 = ~(xz | yz);
        Vector256<float> x2 = xy | xz, y2 = ~Vector256.AndNot(xy, yz), z2 = ~(xz & yz);
        Vector256<float> half = Vector256.Create(0.5f), one = Vector256<float>.One;
        Vector256<float> x3 = x + half, y3 = y + half, z3 = z + half;
        Vector256<float> dx1 = x3 - (x1 & one), dy1 = y3 - (y1 & one), dz1 = z3 - (z1 & one);
        Vector256<float> dx2 = x + Vector256.AndNot(one, x2), dy2 = y + Vector256.AndNot(one, y2), dz2 = z + Vector256.AndNot(one, z2);

        Vector256<int> s = Vector256.Create(unchecked(seed + seedOffset)), nx = Vector256.Create(PrimeX), ny = Vector256.Create(PrimeY), nz = Vector256.Create(PrimeZ);
        var falloff0 = Falloff(x, y, z);
        var sum = Fourth(falloff0) * GradientDot(GradientHash(s ^ cx ^ cy ^ cz), x, y, z);
        sum = Vector256.FusedMultiplyAdd(GradientDot(GradientHash(s ^ cx + (nx & x1.AsInt32()) ^ cy + (ny & y1.AsInt32()) ^ cz + (nz & z1.AsInt32())), dx1, dy1, dz1), Fourth(Falloff(dx1, dy1, dz1)), sum);
        sum = Vector256.FusedMultiplyAdd(GradientDot(GradientHash(s ^ cx + (nx & x2.AsInt32()) ^ cy + (ny & y2.AsInt32()) ^ cz + (nz & z2.AsInt32())), dx2, dy2, dz2), Fourth(Falloff(dx2, dy2, dz2)), sum);
        sum = Vector256.FusedMultiplyAdd(GradientDot(GradientHash(s ^ cx + nx ^ cy + ny ^ cz + nz), x3, y3, z3), Fourth(falloff0 - (back + Vector256.Create(0.75f))), sum);
        return _range.Of(sum);
    }

    private static Vector256<float> Falloff(Vector256<float> x, Vector256<float> y, Vector256<float> z) =>
        Vector256.FusedMultiplyAdd(-z, z, Vector256.FusedMultiplyAdd(-y, y, Vector256.FusedMultiplyAdd(-x, x, Vector256.Create(0.6f))));

    private static Vector256<float> Fourth(Vector256<float> falloff)
    {
        falloff = Vector256.Max(falloff, Vector256<float>.Zero);
        falloff *= falloff;
        return falloff * falloff;
    }
}
