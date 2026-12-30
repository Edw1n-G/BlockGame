using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using static EdwinCraft.Core.Terrain.Generation.Noise.NoiseMath;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>
/// FastNoise2's "Cellular Distance" with Manhattan distances, returning the nearest minus the second nearest: walls
/// around cells of very different size. The noise looks at the points of 27 cells for every sample. These cells are
/// much larger than a chunk, so here a block of samples first finds out which few points can be the nearest two of any.
/// </summary>
internal sealed class CellEdges(float featureScale, int seedOffset, float min, float max, ValueField shift, ValueField size)
{
    private const float Jitter = 0.396144f;
    private readonly float _frequency = 1f / featureScale;
    private readonly OutputRange _range = new(min, max, 0, (1 + Jitter) * (1 + Jitter));
    // Samples that share their points: enough to make up for choosing those, few enough to lie close together.
    private const int Block = 128;
    // A little more than rounding can change a distance by.
    private const float Tolerance = 1e-5f;

    private const float MostPoints = 1 << 16;

    public OutputRange Range => _range;

    /// <summary>See <see cref="TerrainNoise.Cells"/>.</summary>
    public float CellsIn(Vector3 size) => TerrainNoise.Cells(size, new(_frequency));

    /// <summary>See <see cref="TerrainNoise.Fits"/>.</summary>
    /// <param name="alongAxes">Whether the samples lie on a grid along the axes; the shifts and sizes of others take no room.</param>
    public bool Fits(Vector3 extent, bool alongAxes) =>
        TerrainNoise.AtMost(MostPoints, extent, new(_frequency)) && (!alongAxes || shift.Fits(extent) && size.Fits(extent));

    /// <summary>The points of cells, moved by a shift noise and with distances stretched by a size noise.</summary>
    internal sealed class Points
    {
        public int Count;
        /// <summary>The cell, and which way its point is moved from its middle.</summary>
        public float[] CellX = [], CellY = [], CellZ = [], WayX = [], WayY = [], WayZ = [];
        /// <summary>How much the size noise counts for it.</summary>
        public float[] Size = [];
        public float[] Low = [], High = [];

        public void Grow(int count)
        {
            if (Size.Length >= count) return;
            count += 32;
            (CellX, CellY, CellZ, WayX, WayY, WayZ) = (new float[count], new float[count], new float[count], new float[count], new float[count], new float[count]);
            (Size, Low, High) = (new float[count], new float[count], new float[count]);
        }
    }

    /// <summary>One of the <see cref="Points"/>, all in one place for the loop over the samples.</summary>
    internal struct Point
    {
        public float CellX, CellY, CellZ, WayX, WayY, WayZ, Size;
    }

    public sealed class Buffers
    {
        internal float[] Shift = [], Size = [];
        internal readonly Points All = new(), Some = new();
        /// <summary>The points of a block, those that all samples see first.</summary>
        internal Point[] Near = [];
        internal readonly ValueField.Buffers Field = new();
    }

    /// <param name="grid">The grid the positions are on, if they lie along the axes.</param>
    public void Fill(SampleGrid? grid, float[] x, float[] y, float[] z, int count, int seed, float[] result, Buffers buffers)
    {
        if (count == 0) return;
        if (buffers.Shift.Length < count + 8) (buffers.Shift, buffers.Size) = (new float[count + 8], new float[count + 8]);
        Region region;
        if (grid is { } g)
        {
            var shifts = shift.Fill(g, seed, buffers.Shift, buffers.Field);
            var sizes = size.Fill(g, seed, buffers.Size, buffers.Field);
            Repeat(buffers.Shift, count);
            Repeat(buffers.Size, count);
            region = new(new((g.X(0), g.X(g.SizeX - 1)), _frequency), new((g.Y(0), g.Y(g.SizeY - 1)), _frequency), new((g.Z(0), g.Z(g.SizeZ - 1)), _frequency), shifts, sizes);
        }
        else
        {
            shift.Fill(x, y, z, count, seed, buffers.Shift);
            size.Fill(x, y, z, count, seed, buffers.Size);
            region = RegionOf(x, y, z, 0, count, buffers);
        }

        Collect(region, unchecked(seed + seedOffset), buffers.All);
        Choose(buffers.All, buffers.Some, region);
        for (int first = 0; first < count; first += Block) FillBlock(x, y, z, first, Math.Min(count, first + Block), result, buffers);
    }

    private Region RegionOf(float[] x, float[] y, float[] z, int first, int end, Buffers buffers) =>
        new(new(Extremes(x, first, end), _frequency), new(Extremes(y, first, end), _frequency), new(Extremes(z, first, end), _frequency),
            Extremes(buffers.Shift, first, end), Extremes(buffers.Size, first, end));

    /// <summary>All cells in reach of any sample.</summary>
    private static void Collect(in Region region, int seed, Points all)
    {
        int x0 = region.X.First - 1, x1 = region.X.Last + 1, y0 = region.Y.First - 1, y1 = region.Y.Last + 1, z0 = region.Z.First - 1, z1 = region.Z.Last + 1;
        int width = z1 - z0 + 1;
        all.Grow((x1 - x0 + 1) * (y1 - y0 + 1) * width + 8);
        int at = 0;
        // Rows of whole vectors, each written over what is too much of the one before.
        for (int cx = x0; cx <= x1; cx++)
        for (int cy = y0; cy <= y1; cy++, at += width)
        for (int i = 0; i < width; i += 8)
        {
            var cz = Vector256.Create(z0 + i) + Counting;
            var hash = CellHash(Vector256.Create(cx * PrimeX ^ cy * PrimeY ^ seed) ^ cz * Vector256.Create(PrimeZ));
            var (dx, dy, dz) = CellDirection(hash);
            var length = Vector256.Create(Jitter) / Vector256.Sqrt(Vector256.FusedMultiplyAdd(dx, dx, Vector256.FusedMultiplyAdd(dy, dy, dz * dz)));
            Store(Vector256.Create((float)cx), all.CellX, at + i);
            Store(Vector256.Create((float)cy), all.CellY, at + i);
            Store(Vector256.ConvertToSingle(cz), all.CellZ, at + i);
            Store(dx * length, all.WayX, at + i);
            Store(dy * length, all.WayY, at + i);
            Store(dz * length, all.WayZ, at + i);
            Store(Vector256.ConvertToSingle(hash & Vector256.Create(0xffff)) * Vector256.Create(1 / 65535f), all.Size, at + i);
        }
        all.Count = at;
    }

    private void FillBlock(float[] x, float[] y, float[] z, int first, int end, float[] result, Buffers buffers)
    {
        var (seen, partly) = Choose(buffers, RegionOf(x, y, z, first, end, buffers));
        ReadOnlySpan<Point> always = buffers.Near.AsSpan(0, seen), sometimes = buffers.Near.AsSpan(seen, partly);
        Vector256<float> frequency = Vector256.Create(_frequency), none = Vector256.Create(float.PositiveInfinity);
        for (int i = first; i < end; i += 8)
        {
            Vector256<float> px = Load(x, i) * frequency, py = Load(y, i) * frequency, pz = Load(z, i) * frequency;
            Vector256<float> moved = Load(buffers.Shift, i), sized = Load(buffers.Size, i);
            Vector256<float> nearest = none, second = none;
            foreach (ref readonly var point in always)
            {
                var distance = Distance(point, px, py, pz, moved, sized);
                second = Vector256.MaxNative(Vector256.MinNative(second, distance), nearest);
                nearest = Vector256.MinNative(nearest, distance);
            }
            if (partly > 0)
            {
                // The noise looks one cell around the one whose middle is nearest.
                Vector256<float> cx = Vector256.Round(px), cy = Vector256.Round(py), cz = Vector256.Round(pz);
                foreach (ref readonly var point in sometimes)
                {
                    var away = Vector256.MaxNative(Vector256.MaxNative(Vector256.Abs(cx - Vector256.Create(point.CellX)), Vector256.Abs(cy - Vector256.Create(point.CellY))),
                        Vector256.Abs(cz - Vector256.Create(point.CellZ)));
                    var distance = Vector256.ConditionalSelect(Vector256.GreaterThan(away, Vector256<float>.One), none, Distance(point, px, py, pz, moved, sized));
                    second = Vector256.MaxNative(Vector256.MinNative(second, distance), nearest);
                    nearest = Vector256.MinNative(nearest, distance);
                }
            }
            Store(_range.Of(second - nearest), result, i);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Distance(in Point point, Vector256<float> x, Vector256<float> y, Vector256<float> z, Vector256<float> shift, Vector256<float> size)
    {
        var distance = Vector256.Abs(Vector256.FusedMultiplyAdd(Vector256.Create(point.WayX), shift, Vector256.Create(point.CellX) - x))
            + Vector256.Abs(Vector256.FusedMultiplyAdd(Vector256.Create(point.WayY), shift, Vector256.Create(point.CellY) - y))
            + Vector256.Abs(Vector256.FusedMultiplyAdd(Vector256.Create(point.WayZ), shift, Vector256.Create(point.CellZ) - z));
        return distance * Vector256.FusedMultiplyAdd(size, Vector256.Create(point.Size), Vector256<float>.One);
    }

    /// <summary>Keeps the points that a block may need.</summary>
    private static (int Seen, int Partly) Choose(Buffers buffers, in Region region)
    {
        var from = buffers.Some;
        float limit = Reach(from, region);
        if (buffers.Near.Length < from.Count) buffers.Near = new Point[from.Count + 32];
        var near = buffers.Near;
        int seen = 0, partly = near.Length;
        for (int i = 0; i < from.Count; i += 8)
            foreach (int c in new Lanes(Vector256.LessThanOrEqual(Load(from.Low, i), Vector256.Create(limit)), i, from.Count))
                near[float.IsPositiveInfinity(from.High[c]) ? --partly : seen++] = new()
                {
                    CellX = from.CellX[c], CellY = from.CellY[c], CellZ = from.CellZ[c], WayX = from.WayX[c], WayY = from.WayY[c], WayZ = from.WayZ[c], Size = from.Size[c],
                };
        int more = near.Length - partly;
        near.AsSpan(partly).CopyTo(near.AsSpan(seen));
        return (seen, more);
    }

    /// <summary>Keeps the points that any block may need.</summary>
    private static void Choose(Points from, Points to, in Region region)
    {
        float limit = Reach(from, region);
        to.Grow(from.Count + 8);
        int count = 0;
        for (int i = 0; i < from.Count; i++)
        {
            if (from.Low[i] > limit) continue;
            (to.CellX[count], to.CellY[count], to.CellZ[count]) = (from.CellX[i], from.CellY[i], from.CellZ[i]);
            (to.WayX[count], to.WayY[count], to.WayZ[count]) = (from.WayX[i], from.WayY[i], from.WayZ[i]);
            to.Size[count++] = from.Size[i];
        }
        to.Count = count;
    }

    /// <summary>
    /// How far the second nearest point of a sample can be at most. Leaves in <see cref="Points.Low"/> how near each
    /// point can be to any sample, and in <see cref="Points.High"/> how far from any that sees it, infinite where some do not.
    /// </summary>
    private static float Reach(Points from, in Region region)
    {
        // Everything into registers once; what a loop reads from a structure it loads every time.
        Side sx = region.X, sy = region.Y, sz = region.Z;
        Vector256<float> one = Vector256<float>.One, zero = Vector256<float>.Zero, never = Vector256.Create(float.PositiveInfinity), tolerance = Vector256.Create(Tolerance);
        Vector256<float> shift = Vector256.Create((region.Shift.Low + region.Shift.High) / 2), spread = Vector256.Create((region.Shift.High - region.Shift.Low) / 2);
        Vector256<float> smallest = Vector256.Create(region.Size.Low), largest = Vector256.Create(region.Size.High);
        Vector256<float> middleX = Vector256.Create(sx.Middle), middleY = Vector256.Create(sy.Middle), middleZ = Vector256.Create(sz.Middle);
        Vector256<float> extentX = Vector256.Create(sx.Extent), extentY = Vector256.Create(sy.Extent), extentZ = Vector256.Create(sz.Extent);
        Vector256<float> firstX = Vector256.Create((float)sx.First), firstY = Vector256.Create((float)sy.First), firstZ = Vector256.Create((float)sz.First);
        Vector256<float> lastX = Vector256.Create((float)sx.Last), lastY = Vector256.Create((float)sy.Last), lastZ = Vector256.Create((float)sz.Last);
        float nearest = float.PositiveInfinity, second = float.PositiveInfinity;
        for (int i = 0; i < from.Count; i += 8)
        {
            Vector256<float> cx = Load(from.CellX, i), cy = Load(from.CellY, i), cz = Load(from.CellZ, i);
            Vector256<float> wayX = Load(from.WayX, i), wayY = Load(from.WayY, i), wayZ = Load(from.WayZ, i), weight = Load(from.Size, i);
            Vector256<float> dx = Vector256.Abs(Vector256.FusedMultiplyAdd(wayX, shift, cx - middleX)), ex = Vector256.FusedMultiplyAdd(Vector256.Abs(wayX), spread, extentX);
            Vector256<float> dy = Vector256.Abs(Vector256.FusedMultiplyAdd(wayY, shift, cy - middleY)), ey = Vector256.FusedMultiplyAdd(Vector256.Abs(wayY), spread, extentY);
            Vector256<float> dz = Vector256.Abs(Vector256.FusedMultiplyAdd(wayZ, shift, cz - middleZ)), ez = Vector256.FusedMultiplyAdd(Vector256.Abs(wayZ), spread, extentZ);
            var low = Vector256.FusedMultiplyAdd(Vector256.MaxNative(dx - ex, zero) + Vector256.MaxNative(dy - ey, zero) + Vector256.MaxNative(dz - ez, zero),
                Vector256.FusedMultiplyAdd(smallest, weight, one), -tolerance);
            var high = Vector256.FusedMultiplyAdd(dx + ex + dy + ey + dz + ez, Vector256.FusedMultiplyAdd(largest, weight, one), tolerance);
            // The most cells between a sample and one of its 27: seen by some samples, seen by all.
            var some = Vector256.LessThanOrEqual(Vector256.MaxNative(Vector256.MaxNative(Vector256.MaxNative(firstX - cx, cx - lastX),
                Vector256.MaxNative(firstY - cy, cy - lastY)), Vector256.MaxNative(firstZ - cz, cz - lastZ)), one);
            var all = Vector256.LessThanOrEqual(Vector256.MaxNative(Vector256.MaxNative(Vector256.MaxNative(lastX - cx, cx - firstX),
                Vector256.MaxNative(lastY - cy, cy - firstY)), Vector256.MaxNative(lastZ - cz, cz - firstZ)), one);
            Store(Vector256.ConditionalSelect(some, low, never), from.Low, i);
            // A point that some samples do not see says nothing about how far the others are.
            Store(Vector256.ConditionalSelect(all, high, never), from.High, i);
        }
        for (int i = 0; i < from.Count; i++)
        {
            float high = from.High[i];
            if (high < nearest) (nearest, second) = (high, nearest);
            else if (high < second) second = high;
        }
        return MathF.Min(second, float.MaxValue);
    }

    /// <summary>What some samples take up, and the shifts and sizes there.</summary>
    private readonly record struct Region(Side X, Side Y, Side Z, (float Low, float High) Shift, (float Low, float High) Size);

    /// <summary>What some samples take up along one axis, in cells.</summary>
    private readonly struct Side
    {
        public readonly float Middle, Extent;
        /// <summary>The cells with the first and the last sample.</summary>
        public readonly int First, Last;

        public Side((float Low, float High) range, float frequency)
        {
            float low = range.Low * frequency, high = range.High * frequency;
            (Middle, Extent) = ((low + high) / 2, (high - low) / 2);
            (First, Last) = ((int)MathF.Round(low), (int)MathF.Round(high));
        }
    }
}
