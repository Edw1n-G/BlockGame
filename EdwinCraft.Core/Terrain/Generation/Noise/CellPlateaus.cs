using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using static EdwinCraft.Core.Terrain.Generation.Noise.NoiseMath;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>FastNoise2's "Gradient" with plain numbers as offsets.</summary>
internal readonly record struct Slope(Vector3 Factor, Vector3 Offset)
{
    public Vector256<float> At(Vector256<float> x, Vector256<float> y, Vector256<float> z) =>
        Vector256.FusedMultiplyAdd(z + Vector256.Create(Offset.Z), Vector256.Create(Factor.Z),
            Vector256.FusedMultiplyAdd(y + Vector256.Create(Offset.Y), Vector256.Create(Factor.Y), (x + Vector256.Create(Offset.X)) * Vector256.Create(Factor.X)));
}

/// <summary>
/// FastNoise2's "Cellular Lookup" of a slope minus "Simplex" noise: space is split into cells around scattered points,
/// and all of a cell has the value at its point. That makes the ledges and boulders of the terrain.
/// </summary>
internal sealed class CellPlateaus(float featureScale, int seedOffset, Slope slope, SimplexNoise simplex)
{
    private const float Jitter = 0.396144f;
    private readonly float _frequency = 1f / featureScale;

    // How far the slope can change between a sample and the point it takes its value from.
    private readonly float _change = (MathF.Sqrt(3) / 2 + Jitter) * featureScale * slope.Factor.Length();

    /// <summary>The points of all cells that samples of one grid look at, in cells. Worked out when it pays off.</summary>
    public sealed class Buffers
    {
        internal float[] X = [], Y = [], Z = [];
        internal int FirstX, FirstY, FirstZ, Width, Plane, Count;
        internal bool Ready;
        internal bool Boxed;
        internal Boxes Boxes = new();
    }

    /// <summary>
    /// Space cut into boxes of half a cell, each with the few points that are the nearest of any place
    /// in it, whole vectors from <see cref="Start"/> on.
    /// </summary>
    internal sealed class Boxes
    {
        public int FirstX, FirstY, FirstZ, Width, Plane;
        public int[] Start = [], OfX = [];
        /// <summary>The least and the most of the values in a box.</summary>
        public float[] Low = [], High = [];
        public float[] X = [], Y = [], Z = [], Value = [];

        public void Grow(int count, int sizeX)
        {
            if (OfX.Length < sizeX + 8) OfX = new int[sizeX + 8];
            if (Start.Length > count) return;
            (Start, Low, High) = (new int[count + 1], new float[count], new float[count]);
            // Room for all 27 points in every box.
            (X, Y, Z, Value) = (new float[count * 32], new float[count * 32], new float[count * 32], new float[count * 32]);
        }
    }

    // Points that can be worked out in the time one sample needs to look for its own.
    private const int PointsPerSample = 50;
    // Up to this step samples lie so close that many share a box.
    private const int BoxedStep = 2;

    // Boxes hold up to 27 points each; without them the cells are only counted.
    private const float MostBoxes = 1 << 14, MostCells = 1 << 30;

    /// <summary>See <see cref="TerrainNoise.Cells"/>.</summary>
    public float CellsIn(Vector3 size) => TerrainNoise.Cells(size, new(_frequency));

    /// <summary>See <see cref="TerrainNoise.Fits"/>.</summary>
    public bool Fits(Vector3 size, int step) =>
        step <= BoxedStep ? TerrainNoise.AtMost(MostBoxes, size, new(_frequency * 2)) : TerrainNoise.AtMost(MostCells, size, new(_frequency));

    /// <summary>Begins with other samples, given by the box they lie in.</summary>
    public void Begin(Vector3 low, Vector3 high, Buffers b)
    {
        (b.FirstX, b.FirstY, b.FirstZ) = (CellOf(low.X) - 1, CellOf(low.Y) - 1, CellOf(low.Z) - 1);
        int cellsX = CellOf(high.X) + 2 - b.FirstX, cellsY = CellOf(high.Y) + 2 - b.FirstY, cellsZ = CellOf(high.Z) + 2 - b.FirstZ;
        b.Width = cellsX + 7 & ~7;
        b.Plane = b.Width * cellsY;
        b.Count = b.Plane * cellsZ;
        b.Ready = b.Boxed = false;
    }

    /// <summary>Begins with another grid, and tells what the values can be at each sample.</summary>
    public void Bounds(in SampleGrid grid, int seed, float[] low, float[] high, Buffers b)
    {
        Begin(new(grid.X(0), grid.Y(0), grid.Z(0)), new(grid.X(grid.SizeX - 1), grid.Y(grid.SizeY - 1), grid.Z(grid.SizeZ - 1)), b);
        b.Boxed = grid.Step <= BoxedStep;
        if (b.Boxed)
        {
            FindPoints(b, seed);
            FindBoxes(b, grid, seed);
        }
        var boxes = b.Boxes;
        // How far a value is from the slope at the sample.
        Vector256<float> below = Vector256.Create(_change + simplex.Range.Highest), above = Vector256.Create(_change - simplex.Range.Lowest);
        for (int iz = 0, row = 0; iz < grid.SizeZ; iz++)
        for (int iy = 0; iy < grid.SizeY; iy++, row += grid.SizeX)
        {
            Vector256<float> y = Vector256.Create(grid.Y(iy)), z = Vector256.Create(grid.Z(iz));
            var line = b.Boxed ? Vector256.Create((BoxOf(grid.Z(iz)) - boxes.FirstZ) * boxes.Plane + (BoxOf(grid.Y(iy)) - boxes.FirstY) * boxes.Width) : default;
            for (int ix = 0; ix < grid.SizeX; ix += 8)
            {
                if (b.Boxed)
                {
                    var box = line + Load(boxes.OfX, ix);
                    Store(Pick(boxes.Low, box), low, row + ix);
                    Store(Pick(boxes.High, box), high, row + ix);
                    continue;
                }
                var middle = slope.At(Vector256.ConvertToSingle(Vector256.Create(grid.StartX) + (Vector256.Create(ix) + Counting) * Vector256.Create(grid.Step)), y, z);
                Store(middle - below, low, row + ix);
                Store(middle + above, high, row + ix);
            }
        }
    }

    // All samples of a cell look at the same points. Half a cell does not mix samples of two.
    private int BoxOf(float position) => (int)MathF.Floor(position * _frequency * 2);

    // From the middle of a box to its sides.
    private const float Half = 0.25f;

    private void FindBoxes(Buffers b, in SampleGrid grid, int seed)
    {
        var boxes = b.Boxes;
        (boxes.FirstX, boxes.FirstY, boxes.FirstZ) = (BoxOf(grid.X(0)), BoxOf(grid.Y(0)), BoxOf(grid.Z(0)));
        int endX = BoxOf(grid.X(grid.SizeX - 1)) + 1, endY = BoxOf(grid.Y(grid.SizeY - 1)) + 1, endZ = BoxOf(grid.Z(grid.SizeZ - 1)) + 1;
        boxes.Width = endX - boxes.FirstX;
        boxes.Plane = boxes.Width * (endY - boxes.FirstY);
        boxes.Grow(boxes.Plane * (endZ - boxes.FirstZ), grid.SizeX);
        for (int i = 0; i < grid.SizeX; i++) boxes.OfX[i] = BoxOf(grid.X(i)) - boxes.FirstX;

        int box = 0, at = 0;
        for (int bz = boxes.FirstZ; bz < endZ; bz++)
        for (int by = boxes.FirstY; by < endY; by++)
        for (int bx = boxes.FirstX; bx < endX; bx++, box++)
        {
            float x = bx * 0.5f + Half, y = by * 0.5f + Half, z = bz * 0.5f + Half;
            int first = ((int)MathF.Round(z) - 1 - b.FirstZ) * b.Plane + ((int)MathF.Round(y) - 1 - b.FirstY) * b.Width + (int)MathF.Round(x) - 1 - b.FirstX;
            boxes.Start[box] = at;
            int end = Choose(b, boxes, first, x, y, z, at);
            Vector256<float> low = Vector256.Create(float.PositiveInfinity), high = -low;
            for (int i = at; i < end; i += 8)
            {
                var value = ValueOf(Load(boxes.X, i), Load(boxes.Y, i), Load(boxes.Z, i), seed);
                Store(value, boxes.Value, i);
                (low, high) = (Vector256.MinNative(low, value), Vector256.MaxNative(high, value));
            }
            (boxes.Low[box], boxes.High[box]) = (Lowest(low), Highest(high));
            at = end;
        }
        boxes.Start[box] = at;
    }

    // Keeps the points whose surroundings reach into the box: those not farther than the middle's nearest everywhere in it.
    private static int Choose(Buffers b, Boxes boxes, int first, float x, float y, float z, int start)
    {
        int nearest = Nearest(b, first, x, y, z), end = start;
        Vector128<float> bx = Vector128.Create(b.X[nearest]), by = Vector128.Create(b.Y[nearest]), bz = Vector128.Create(b.Z[nearest]);
        Vector128<float> px = Vector128.Create(x), py = Vector128.Create(y), pz = Vector128.Create(z), reach = Vector128.Create(2 * Half);
        var limit = (bx - px) * (bx - px) + (by - py) * (by - py) + (bz - pz) * (bz - pz) + Vector128.Create(1e-5f);
        for (int k = 0; k < 3; k++, first += b.Plane)
        for (int j = 0, at = first; j < 3; j++, at += b.Width)
        {
            Vector128<float> cx = Vector128.LoadUnsafe(ref b.X[at]), cy = Vector128.LoadUnsafe(ref b.Y[at]), cz = Vector128.LoadUnsafe(ref b.Z[at]);
            var distance = (cx - px) * (cx - px) + (cy - py) * (cy - py) + (cz - pz) * (cz - pz);
            // The difference of two squared distances changes evenly through space.
            var change = (Vector128.Abs(cx - bx) + Vector128.Abs(cy - by) + Vector128.Abs(cz - bz)) * reach;
            uint keep = Vector128.LessThanOrEqual(distance - change, limit).ExtractMostSignificantBits() & 7;
            for (; keep != 0; keep &= keep - 1, end++)
            {
                int point = at + BitOperations.TrailingZeroCount(keep);
                (boxes.X[end], boxes.Y[end], boxes.Z[end]) = (b.X[point], b.Y[point], b.Z[point]);
            }
        }
        // Once more the nearest, which changes nothing.
        for (; (end - start & 7) != 0; end++) (boxes.X[end], boxes.Y[end], boxes.Z[end]) = (b.X[nearest], b.Y[nearest], b.Z[nearest]);
        return end;
    }

    private int CellOf(float position) => (int)MathF.Round(position * _frequency);

    private void FindPoints(Buffers b, int seed)
    {
        b.Ready = true;
        if (b.X.Length < b.Count + 8) (b.X, b.Y, b.Z) = (new float[b.Count + 8], new float[b.Count + 8], new float[b.Count + 8]);
        for (int at = 0; at < b.Count; at += 8)
        {
            var (x, y, z) = PointsOf(Vector256.Create(b.FirstX + at % b.Width) + Counting, Vector256.Create(b.FirstY + at % b.Plane / b.Width), Vector256.Create(b.FirstZ + at / b.Plane), seed);
            Store(x, b.X, at);
            Store(y, b.Y, at);
            Store(z, b.Z, at);
        }
    }

    /// <summary>The values at some samples of the grid, given in whole vectors.</summary>
    public void Fill(float[] x, float[] y, float[] z, int count, int seed, float[] result, Buffers b)
    {
        if (b.Boxed)
        {
            for (int i = 0; i < count; i++) result[i] = InBox(b.Boxes, x[i], y[i], z[i]);
            return;
        }
        if (!b.Ready && b.Count <= count * PointsPerSample) FindPoints(b, seed);
        Span<int> nearest = stackalloc int[8];
        for (int i = 0; i < count; i += 8)
        {
            Vector256<float> px = Load(x, i), py = Load(y, i), pz = Load(z, i);
            if (!b.Ready) { Store(At(px, py, pz, seed), result, i); continue; }
            var frequency = Vector256.Create(_frequency);
            (px, py, pz) = (px * frequency, py * frequency, pz * frequency);
            // The noise looks one cell around the one whose middle is nearest.
            var first = (Vector256.ConvertToInt32Native(Vector256.Round(pz)) - Vector256.Create(b.FirstZ + 1)) * Vector256.Create(b.Plane)
                + (Vector256.ConvertToInt32Native(Vector256.Round(py)) - Vector256.Create(b.FirstY + 1)) * Vector256.Create(b.Width)
                + Vector256.ConvertToInt32Native(Vector256.Round(px)) - Vector256.Create(b.FirstX + 1);
            for (int lane = 0; lane < 8; lane++) nearest[lane] = Nearest(b, first[lane], px[lane], py[lane], pz[lane]);
            var at = Vector256.Create<int>(nearest);
            Store(ValueOf(Pick(b.X, at), Pick(b.Y, at), Pick(b.Z, at), seed), result, i);
        }
    }

    private float InBox(Boxes boxes, float x, float y, float z)
    {
        int box = (BoxOf(z) - boxes.FirstZ) * boxes.Plane + (BoxOf(y) - boxes.FirstY) * boxes.Width + BoxOf(x) - boxes.FirstX;
        int at = boxes.Start[box], end = boxes.Start[box + 1];
        if (boxes.Low[box] == boxes.High[box]) return boxes.Low[box];
        Vector256<float> px = Vector256.Create(x * _frequency), py = Vector256.Create(y * _frequency), pz = Vector256.Create(z * _frequency);
        Vector256<float> best = Vector256.Create(float.PositiveInfinity), value = default;
        for (; at < end; at += 8)
        {
            Vector256<float> dx = Load(boxes.X, at) - px, dy = Load(boxes.Y, at) - py, dz = Load(boxes.Z, at) - pz;
            var distance = Vector256.FusedMultiplyAdd(dz, dz, Vector256.FusedMultiplyAdd(dy, dy, dx * dx));
            value = Vector256.ConditionalSelect(Vector256.LessThan(distance, best), Load(boxes.Value, at), value);
            best = Vector256.MinNative(best, distance);
        }
        return value[BitOperations.TrailingZeroCount(Vector256.Equals(best, Vector256.Create(Lowest(best))).ExtractMostSignificantBits())];
    }

    // Which of the 27 points from the first cell on is the nearest.
    private static int Nearest(Buffers b, int first, float x, float y, float z)
    {
        ref float xs = ref MemoryMarshal.GetArrayDataReference(b.X), ys = ref MemoryMarshal.GetArrayDataReference(b.Y), zs = ref MemoryMarshal.GetArrayDataReference(b.Z);
        Vector128<float> px = Vector128.Create(x), py = Vector128.Create(y), pz = Vector128.Create(z);
        // Three of four lanes count.
        var fourth = Vector128.Create(0, 0, 0, float.PositiveInfinity);
        var best = Vector128.Create(float.PositiveInfinity);
        Vector128<int> which = default, cells = Vector128.Create(0, 1, 2, 3) + Vector128.Create(first);
        for (int k = 0; k < 3; k++, first += b.Plane, cells += Vector128.Create(b.Plane))
        {
            var row = cells;
            for (int j = 0, at = first; j < 3; j++, at += b.Width, row += Vector128.Create(b.Width))
            {
                Vector128<float> dx = Vector128.LoadUnsafe(ref xs, (nuint)at) - px, dy = Vector128.LoadUnsafe(ref ys, (nuint)at) - py, dz = Vector128.LoadUnsafe(ref zs, (nuint)at) - pz;
                var distance = Vector128.FusedMultiplyAdd(dz, dz, Vector128.FusedMultiplyAdd(dy, dy, Vector128.FusedMultiplyAdd(dx, dx, fourth)));
                which = Vector128.ConditionalSelect(Vector128.LessThan(distance, best).AsInt32(), row, which);
                best = Vector128.MinNative(best, distance);
            }
        }
        var least = Vector128.MinNative(best, Vector128.Shuffle(best, Vector128.Create(2, 3, 0, 1)));
        least = Vector128.MinNative(least, Vector128.Shuffle(least, Vector128.Create(1, 0, 3, 2)));
        return which[BitOperations.TrailingZeroCount(Vector128.Equals(best, least).ExtractMostSignificantBits())];
    }

    // The points of cells, in cells.
    private (Vector256<float> X, Vector256<float> Y, Vector256<float> Z) PointsOf(Vector256<int> cx, Vector256<int> cy, Vector256<int> cz, int seed)
    {
        var (dx, dy, dz) = CellDirection(CellHash(cx * Vector256.Create(PrimeX) ^ cy * Vector256.Create(PrimeY) ^ cz * Vector256.Create(PrimeZ) ^ Vector256.Create(unchecked(seed + seedOffset))));
        var length = Vector256.Create(Jitter) / Vector256.Sqrt(Vector256.FusedMultiplyAdd(dx, dx, Vector256.FusedMultiplyAdd(dy, dy, dz * dz)));
        return (Vector256.FusedMultiplyAdd(dx, length, Vector256.ConvertToSingle(cx)), Vector256.FusedMultiplyAdd(dy, length, Vector256.ConvertToSingle(cy)),
            Vector256.FusedMultiplyAdd(dz, length, Vector256.ConvertToSingle(cz)));
    }

    private Vector256<float> ValueOf(Vector256<float> x, Vector256<float> y, Vector256<float> z, int seed)
    {
        var scale = Vector256.Create(featureScale);
        (x, y, z) = (x * scale, y * scale, z * scale);
        return slope.At(x, y, z) - simplex.At(x, y, z, unchecked(seed + 1));
    }

    /// <summary>The values at eight positions that may lie far apart.</summary>
    public Vector256<float> At(Vector256<float> x, Vector256<float> y, Vector256<float> z, int seed)
    {
        Span<float> nearX = stackalloc float[8], nearY = stackalloc float[8], nearZ = stackalloc float[8];
        for (int i = 0; i < 8; i++) (nearX[i], nearY[i], nearZ[i]) = Nearest(x[i] * _frequency, y[i] * _frequency, z[i] * _frequency, seed);
        return ValueOf(Vector256.Create<float>(nearX), Vector256.Create<float>(nearY), Vector256.Create<float>(nearZ), seed);
    }

    // The points of the 27 cells around the origin, those of the 8 between which a sample lies first.
    private static readonly Vector256<int>[] AroundX = Around(0), AroundY = Around(1), AroundZ = Around(2);

    private static Vector256<int>[] Around(int axis)
    {
        var offsets = Enumerable.Range(0, 27).Select(i => new[] { i % 3, i / 3 % 3, i / 9 }.Select(o => o == 2 ? -1 : o).ToArray())
            .OrderBy(o => o.Contains(-1)).Select(o => o[axis]).ToList();
        while (offsets.Count < 32) offsets.Add(offsets[0]); // Once more the first, which changes nothing.
        return [.. offsets.Chunk(8).Select(c => Vector256.Create(c))];
    }

    private (float X, float Y, float Z) Nearest(float x, float y, float z, int seed)
    {
        // Outwards from the cell whose middle is nearest: first towards the sample, then away from it.
        float cx = MathF.Round(x), cy = MathF.Round(y), cz = MathF.Round(z);
        int sx = x < cx ? -1 : 1, sy = y < cy ? -1 : 1, sz = z < cz ? -1 : 1;
        Vector256<float> bestX = default, bestY = default, bestZ = default, best = Vector256.Create(float.PositiveInfinity);
        for (int i = 0; i < 4; i++)
        {
            var (px, py, pz) = PointsOf(Vector256.Create((int)cx) + AroundX[i] * Vector256.Create(sx), Vector256.Create((int)cy) + AroundY[i] * Vector256.Create(sy),
                Vector256.Create((int)cz) + AroundZ[i] * Vector256.Create(sz), seed);
            Vector256<float> dx = px - Vector256.Create(x), dy = py - Vector256.Create(y), dz = pz - Vector256.Create(z);
            var distance = Vector256.FusedMultiplyAdd(dz, dz, Vector256.FusedMultiplyAdd(dy, dy, dx * dx));
            var closer = Vector256.LessThan(distance, best);
            (bestX, bestY, bestZ, best) = (Vector256.ConditionalSelect(closer, px, bestX), Vector256.ConditionalSelect(closer, py, bestY),
                Vector256.ConditionalSelect(closer, pz, bestZ), Vector256.MinNative(best, distance));
            if (i > 0) continue;
            // The points on the far sides are at least this far away; mostly that ends the search.
            float side = 1 + MathF.Min(MathF.Abs(x - cx), MathF.Min(MathF.Abs(y - cy), MathF.Abs(z - cz))) - Jitter;
            if (Vector256.LessThanAny(best, Vector256.Create(side * side))) break;
        }
        var (low, high) = (best.GetLower(), best.GetUpper());
        var least = Vector128.MinNative(low, high);
        least = Vector128.MinNative(least, Vector128.Shuffle(least, Vector128.Create(2, 3, 0, 1)));
        least = Vector128.MinNative(least, Vector128.Shuffle(least, Vector128.Create(1, 0, 3, 2)));
        int lane = BitOperations.TrailingZeroCount(Vector256.Equals(best, Vector256.Create(least, least)).ExtractMostSignificantBits());
        return (bestX[lane], bestY[lane], bestZ[lane]);
    }
}
