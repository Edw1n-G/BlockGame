using System.Numerics;
using System.Runtime.Intrinsics;
using static EdwinCraft.Core.Terrain.Generation.Noise.NoiseMath;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>FastNoise2's "Value" noise below a "Domain Axis Scale".</summary>
internal sealed class ValueField(float scaleX, float scaleY, float scaleZ, float featureScale, int seedOffset, float min, float max)
{
    private readonly float _frequency = 1f / featureScale;
    private readonly OutputRange _range = new(min, max, -ValueBounds, ValueBounds);

    // More than the built-in terrain has on the coarsest level.
    private const float MostCorners = 1 << 20;

    /// <summary>See <see cref="TerrainNoise.Fits"/>.</summary>
    public bool Fits(Vector3 size) => TerrainNoise.AtMost(MostCorners, size, new Vector3(scaleX, scaleY, scaleZ) * _frequency);

    public sealed class Buffers
    {
        internal float[] Near = [], Far = [], Sheet = [], Line = [], WeightX = [];
        internal int[] CellX = [], CellY = [];
        internal float[] WeightY = [];
    }

    /// <summary>The field on a grid along the axes, where the interpolation is done one axis after the other.</summary>
    /// <returns>What all values lie between.</returns>
    public (float Low, float High) Fill(in SampleGrid grid, int seed, float[] result, Buffers b)
    {
        seed += seedOffset;
        int sizeX = grid.SizeX;
        if (b.CellX.Length < sizeX + 8) (b.CellX, b.WeightX) = (new int[sizeX + 8], new float[sizeX + 8]);
        if (b.CellY.Length < grid.SizeY) (b.CellY, b.WeightY) = (new int[grid.SizeY], new float[grid.SizeY]);
        for (int i = 0; i < sizeX; i++) (b.CellX[i], b.WeightX[i]) = Place(grid.X(i), scaleX);
        for (int i = 0; i < grid.SizeY; i++) (b.CellY[i], b.WeightY[i]) = Place(grid.Y(i), scaleY);
        int firstX = b.CellX[0], firstY = b.CellY[0];
        int cornersX = b.CellX[sizeX - 1] + 2 - firstX, cornersY = b.CellY[grid.SizeY - 1] + 2 - firstY;
        for (int i = 0; i < sizeX; i++) b.CellX[i] -= firstX;
        // One more vector, so that reading the next corner stays inside.
        int width = cornersX + 7 & ~7, plane = width * cornersY;
        if (b.Near.Length < plane) (b.Near, b.Far, b.Sheet) = (new float[plane], new float[plane], new float[plane]);
        if (b.Line.Length < width + 8) b.Line = new float[width + 8];

        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        // Which layers of corners Near and Far hold. Far levels skip most: keeping all would take megabytes there.
        int nearZ = 0, farZ = 0;
        bool any = false;
        bool few = cornersX <= 8;
        for (int iz = 0, row = 0; iz < grid.SizeZ; iz++)
        {
            var (cz, wz) = Place(grid.Z(iz), scaleZ);
            if (!any || nearZ != cz)
            {
                if (any && farZ == cz) (b.Near, b.Far) = (b.Far, b.Near);
                else Layer(b.Near, cz);
                Layer(b.Far, cz + 1);
                (nearZ, farZ, any) = (cz, cz + 1, true);
            }
            for (int i = 0; i < plane; i += 8) Store(Lerp(Load(b.Near, i), Load(b.Far, i), Vector256.Create(wz)), b.Sheet, i);
            for (int iy = 0; iy < grid.SizeY; iy++, row += sizeX)
            {
                int before = (b.CellY[iy] - firstY) * width;
                var wy = Vector256.Create(b.WeightY[iy]);
                if (few)
                {
                    var line = Lerp(Load(b.Sheet, before), Load(b.Sheet, before + width), wy);
                    for (int i = 0; i < sizeX; i += 8)
                    {
                        var cell = Load(b.CellX, i);
                        Store(_range.Of(Lerp(Vector256.ShuffleNative(line, cell), Vector256.ShuffleNative(line, cell + Vector256<int>.One), Load(b.WeightX, i))), result, row + i);
                    }
                    continue;
                }
                for (int i = 0; i < width; i += 8) Store(Lerp(Load(b.Sheet, before + i), Load(b.Sheet, before + width + i), wy), b.Line, i);
                for (int i = 0; i < sizeX; i += 8)
                {
                    var cell = Load(b.CellX, i);
                    Store(_range.Of(Lerp(Pick(b.Line, cell), Pick(b.Line, cell + Vector256<int>.One), Load(b.WeightX, i))), result, row + i);
                }
            }
        }
        // Between corners the field stays between them; the last vector of a row may hold some that are not used.
        Vector256<float> ends = _range.Of(Vector256.Create(low, high, low, high, low, high, low, high));
        return (Lowest(ends), Highest(ends));

        void Layer(float[] corners, int cellZ)
        {
            for (int j = 0, at = 0; j < cornersY; j++)
            {
                int yz = unchecked((firstY + j) * PrimeY ^ cellZ * PrimeZ ^ seed);
                var x = (Vector256.Create(firstX) + Counting) * Vector256.Create(PrimeX);
                for (int i = 0; i < width; i += 8, at += 8, x += Vector256.Create(unchecked(8 * PrimeX))) Store(CornerValue(x ^ Vector256.Create(yz)), corners, at);
            }
            var (least, most) = Extremes(corners, 0, plane);
            (low, high) = (MathF.Min(low, least), MathF.Max(high, most));
        }
    }

    /// <summary>The field at any positions, given in whole vectors.</summary>
    public void Fill(float[] x, float[] y, float[] z, int count, int seed, float[] result)
    {
        seed += seedOffset;
        // Neighboring samples mostly lie in the same cell: its corners are kept.
        Vector256<float> lastX = Vector256.Create(float.NaN), lastY = lastX, lastZ = lastX;
        Vector256<float> c000 = default, c100 = default, c010 = default, c110 = default, c001 = default, c101 = default, c011 = default, c111 = default;
        for (int i = 0; i < count; i += 8)
        {
            var px = Load(x, i) * Vector256.Create(scaleX) * Vector256.Create(_frequency);
            var py = Load(y, i) * Vector256.Create(scaleY) * Vector256.Create(_frequency);
            var pz = Load(z, i) * Vector256.Create(scaleZ) * Vector256.Create(_frequency);
            Vector256<float> fx = Vector256.Floor(px), fy = Vector256.Floor(py), fz = Vector256.Floor(pz);
            // As bits: cells 1 and -1 differ only in the sign, which as numbers would be a zero.
            if (((fx ^ lastX) | (fy ^ lastY) | (fz ^ lastZ)).AsInt32() != Vector256<int>.Zero)
            {
                (lastX, lastY, lastZ) = (fx, fy, fz);
                var x0 = Vector256.ConvertToInt32Native(fx) * Vector256.Create(PrimeX);
                var y0 = Vector256.ConvertToInt32Native(fy) * Vector256.Create(PrimeY);
                var z0 = Vector256.ConvertToInt32Native(fz) * Vector256.Create(PrimeZ);
                var x1 = x0 + Vector256.Create(PrimeX);
                var y1 = y0 + Vector256.Create(PrimeY);
                var z1 = z0 + Vector256.Create(PrimeZ) ^ Vector256.Create(seed);
                z0 ^= Vector256.Create(seed);
                Vector256<int> yz00 = y0 ^ z0, yz10 = y1 ^ z0, yz01 = y0 ^ z1, yz11 = y1 ^ z1;
                c000 = CornerValue(x0 ^ yz00); c100 = CornerValue(x1 ^ yz00);
                c010 = CornerValue(x0 ^ yz10); c110 = CornerValue(x1 ^ yz10);
                c001 = CornerValue(x0 ^ yz01); c101 = CornerValue(x1 ^ yz01);
                c011 = CornerValue(x0 ^ yz11); c111 = CornerValue(x1 ^ yz11);
            }
            Vector256<float> wx = Hermite(px - fx), wy = Hermite(py - fy), wz = Hermite(pz - fz);
            // In the order of the grid, so that both round alike and a plant finds exactly the ground of the chunk.
            Store(_range.Of(Lerp(Lerp(Lerp(c000, c001, wz), Lerp(c010, c011, wz), wy), Lerp(Lerp(c100, c101, wz), Lerp(c110, c111, wz), wy), wx)), result, i);
        }
    }

    private (int Cell, float Weight) Place(float position, float scale)
    {
        float p = position * scale * _frequency, cell = MathF.Floor(p);
        return ((int)cell, Hermite(p - cell));
    }
}
