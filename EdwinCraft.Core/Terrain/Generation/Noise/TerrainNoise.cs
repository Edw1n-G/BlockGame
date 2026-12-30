using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using static EdwinCraft.Core.Terrain.Generation.Noise.NoiseMath;
using Kind = EdwinCraft.Core.Terrain.Generation.Noise.NodeTree.Kind;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>What a density is computed for. The side of the surface is always right; other values may be left open.</summary>
internal enum DensityUse
{
    /// <summary>Every value is the density.</summary>
    Exact,
    /// <summary>Rock near the surface can be told from rock below it (<see cref="TerrainGenerator.IsNearSurface"/>).</summary>
    Blocks,
    /// <summary>The values next to the surface are the density, so it can be placed between them.</summary>
    Surface,
}

/// <summary>
/// The density of the default world graph and of the one with the sea before it, worked out only as far as it is needed.
/// The graph is the lower of two parts: plateaus that follow the height, and walls between large cells (twice, once
/// turned) with a little roughness. The default one adds a slope over the height, which ends the ground.
/// FastNoise2 computes all of it for every sample; here most samples are settled by the first walls.
/// </summary>
internal sealed class TerrainNoise
{
    private readonly CellPlateaus _plateaus;
    private readonly PerlinOctaves _roughness;
    private readonly float _roughnessFactor, _roughnessLow, _roughnessHigh;
    private readonly CellEdges _walls, _turnedWalls;
    private readonly int _turnedSeed;
    private readonly float _wallSmoothness, _smoothness;
    // Added to all of it.
    private readonly Slope _slope;
    private readonly ThreadLocal<Buffers> _buffers = new(() => new());

    private sealed class Buffers
    {
        // For every sample; what a sample did not need holds an old value. Low and High: what its density can still be.
        public float[] X = [], Y = [], Z = [], Slope = [], Walls = [], TurnedWalls = [], Plateaus = [], PlateauLow = [], PlateauHigh = [], Low = [], High = [];
        public Known[] Known = [];
        public byte[] Wanted = [];
        // For the samples that need a noise, one after the other.
        public int[] Which = [], Missing = [];
        public float[] SomeX = [], SomeY = [], SomeZ = [], Values = [];
        public readonly CellEdges.Buffers Edges = new();
        public readonly CellPlateaus.Buffers Points = new();

        public void Grow(int length)
        {
            if (X.Length >= length) return;
            (X, Y, Z, Walls, TurnedWalls, Plateaus, Low, High) = (New(), New(), New(), New(), New(), New(), New(), New());
            (PlateauLow, PlateauHigh, SomeX, SomeY, SomeZ, Values) = (New(), New(), New(), New(), New(), New());
            Slope = New();
            (Which, Missing, Known, Wanted) = (new int[length], new int[length], new Known[length], new byte[length]);
            float[] New() => new float[length];
        }
    }

    /// <summary>The last noise a sample got.</summary>
    private enum Known : byte { Walls, TurnedWalls, Plateaus, All }

    private TerrainNoise(NodeTree tree)
    {
        if (tree.Type == Kind.Add)
        {
            _slope = SlopeOf(Expect(tree.Sources[0], Kind.Gradient));
            tree = tree.InputAt(0, 0).Node ?? throw new OtherShapeException();
        }
        Expect(tree, Kind.MinSmooth);
        var lookup = Expect(tree.Sources[0], Kind.CellularLookup);
        _smoothness = Scale(Number(tree, 1, 0.1f));

        // Plateaus: slope - simplex at the points.
        Require(lookup.Int(2, 1) == 1 && Number(lookup, 1, 1) == 1 && Number(lookup, 2, 0) == 0);
        var difference = Expect(lookup.Sources[0], Kind.Subtract);
        var gradient = Expect(difference.InputAt(0, 0).Node, Kind.Gradient);
        var simplex = Expect(difference.InputAt(1, 0).Node, Kind.Simplex);
        _plateaus = new(Scale(lookup.Float(0, 100)), lookup.Int(1, 0), SlopeOf(gradient),
            new(Scale(simplex.Float(0, 100)), simplex.Int(1, 0), simplex.Float(2, -1), simplex.Float(3, 1)));

        var rest = Expect(tree.InputAt(0, 0).Node, Kind.Subtract);
        var product = Expect(rest.InputAt(0, 0).Node, Kind.Multiply);
        _roughnessFactor = Number(product, 0, 0);
        var octaves = Expect(product.Sources[0], Kind.FractalFBm);
        var perlin = Expect(octaves.Sources[0], Kind.Perlin);
        _roughness = new(Scale(perlin.Float(0, 100)), perlin.Int(1, 0), perlin.Float(2, -1), perlin.Float(3, 1),
            octaves.Int(0, 3), octaves.Float(1, 2), Number(octaves, 0, 0.5f), Number(octaves, 1, 0));

        var (lowest, highest) = _roughness.Bounds;
        (_roughnessLow, _roughnessHigh) = (MathF.Min(lowest * _roughnessFactor, highest * _roughnessFactor), MathF.Max(lowest * _roughnessFactor, highest * _roughnessFactor));

        var both = Expect(rest.InputAt(1, 0).Node, Kind.MinSmooth);
        _wallSmoothness = Scale(Number(both, 1, 0.1f));
        var turned = Expect(both.Sources[0], Kind.DomainRotatePlane);
        Require(turned.Int(0, 0) == 1);
        var seed = Expect(turned.Sources[0], Kind.SeedOffset);
        _turnedSeed = seed.Int(0, 1);
        _turnedWalls = Walls(seed.Sources[0]);
        _walls = Walls(both.InputAt(0, 0).Node);

        static Slope SlopeOf(NodeTree node) =>
            new(new(node.Float(0, 0), node.Float(1, 0), node.Float(2, 0)), new(Number(node, 0, 0), Number(node, 1, 0), Number(node, 2, 0)));

        CellEdges Walls(NodeTree? node)
        {
            node = Expect(node, Kind.CellularDistance);
            // Manhattan distance, nearest minus second nearest.
            Require(node.Int(4, 1) == 2 && node.Int(5, 0) == 0 && node.Int(6, 1) == 1 && node.Int(7, 0) == 2);
            return new(Scale(node.Float(0, 100)), node.Int(1, 0), node.Float(2, -1), node.Float(3, 1), Field(node.InputAt(1, 1).Node), Field(node.InputAt(2, 0).Node));
        }

        ValueField Field(NodeTree? node)
        {
            var scale = Expect(node, Kind.DomainAxisScale);
            var value = Expect(scale.Sources[0], Kind.Value);
            return new(Scale(scale.Float(0, 1)), Scale(scale.Float(1, 1)), Scale(scale.Float(2, 1)), Scale(value.Float(0, 100)), value.Int(1, 0), value.Float(2, -1), value.Float(3, 1));
        }
    }

    // Zero and less turn a noise around or into nothing: FastNoise2 knows what to do then.
    private static float Scale(float scale)
    {
        Require(scale > 0 && float.IsFinite(scale));
        return scale;
    }

    /// <summary>
    /// Whether the noises are coarse enough for a grid. They first work out all cells the grid lies in, and a live edit
    /// can make these so small that they would take all memory.
    /// </summary>
    public bool Fits(in SampleGrid grid)
    {
        var size = new Vector3(grid.SizeX, grid.SizeY, grid.SizeZ) * grid.Step;
        return _plateaus.Fits(size, grid.Step) && _walls.Fits(size, true) && _turnedWalls.Fits(new(size.Length()), false);
    }

    /// <summary>Whether there are at most so many cells in a grid, with those around it.</summary>
    internal static bool AtMost(float most, Vector3 size, Vector3 cellsPerBlock) => Cells(size, cellsPerBlock) <= most;

    /// <summary>About how many cells a box touches, with those around it.</summary>
    internal static float Cells(Vector3 size, Vector3 cellsPerBlock)
    {
        var cells = size * cellsPerBlock + new Vector3(4);
        return cells.X * cells.Y * cells.Z;
    }

    private sealed class OtherShapeException : Exception;

    private static void Require(bool condition) { if (!condition) throw new OtherShapeException(); }

    private static NodeTree Expect(NodeTree? node, Kind kind)
    {
        Require(node?.Type == kind);
        return node!;
    }

    private static float Number(NodeTree node, int input, float normal)
    {
        var value = node.InputAt(input, normal);
        Require(value.Node is null);
        return value.Number;
    }

    /// <summary>Null when the tree is built differently or a scale or smoothness in it is not positive; other numbers may be any.</summary>
    public static TerrainNoise? TryCreate(string encodedTree)
    {
        if (NodeTree.Decode(encodedTree) is not { } tree) return null;
        try { return new(tree); }
        catch (OtherShapeException) { return null; }
    }

    /// <summary>
    /// Computes the density as far as <paramref name="use"/> needs it. The noises come one after the other, each only for
    /// the samples whose side of the surface is still open given the least and the most the missing ones can add. Where
    /// it is settled, the result is some number on that side.
    /// </summary>
    public void Fill(Span<float> density, in SampleGrid grid, int seed, DensityUse use)
    {
        var b = _buffers.Value!;
        int count = grid.Length, whole = count + 7 & ~7;
        b.Grow(whole + 8);
        Place(grid, b);
        _walls.Fill(grid, b.X, b.Y, b.Z, whole, seed, b.Walls, b.Edges);
        _plateaus.Bounds(grid, seed, b.PlateauLow, b.PlateauHigh, b.Points);
        Array.Clear(b.Known, 0, count);
        if (use == DensityUse.Exact)
        {
            for (int i = 0; i < count; i++) b.Which[i] = i;
            AddMissing(b, count, seed);
        }
        else
        {
            Bound(b, whole);
            int open = Open(b, grid, use);
            Add(b, b.Which, open, Known.TurnedWalls, seed);
            open = StillOpen(b, open, grid, use);
            Add(b, b.Which, open, Known.Plateaus, seed);
            open = StillOpen(b, open, grid, use);
            Add(b, b.Which, open, Known.All, seed);
            if (use == DensityUse.Surface) AddMissing(b, Crossings(b, grid), seed);
        }
        for (int i = 0; i < whole; i += 8) Store((Load(b.Low, i) + Load(b.High, i)) * Vector256.Create(0.5f), b.Values, i);
        b.Values.AsSpan(0, count).CopyTo(density);
    }

    // Single samples worked out together, and how many cells they may lie in.
    private const int Together = 1024;
    private const float MostWallCells = 256, MostPlateauCells = 1 << 14;

    /// <summary>
    /// The density at single positions, to the last bit what <see cref="Fill(Span{float}, in SampleGrid, int, DensityUse)"/>
    /// gives there. Positions in a row should lie close together.
    /// </summary>
    public void Fill(Span<float> density, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z, float offsetX, float offsetZ, int seed)
    {
        var b = _buffers.Value!;
        var offset = new Vector3(offsetX, 0, offsetZ);
        for (int first = 0, end; first < x.Length; first = end)
        {
            Vector3 low = new(float.PositiveInfinity), high = -low;
            for (end = first; end < x.Length && end - first < Together; end++)
            {
                var position = new Vector3(x[end], y[end], z[end]) + offset;
                Vector3 lower = Vector3.Min(low, position), upper = Vector3.Max(high, position);
                if (end > first && !(_walls.CellsIn(upper - lower) <= MostWallCells && _plateaus.CellsIn(upper - lower) <= MostPlateauCells)) break;
                (low, high) = (lower, upper);
            }
            FillSome(density[first..end], x[first..end], y[first..end], z[first..end], offset, low, high, seed, b);
        }
    }

    private void FillSome(Span<float> density, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z, Vector3 offset, Vector3 low, Vector3 high, int seed, Buffers b)
    {
        int count = x.Length, whole = count + 7 & ~7;
        b.Grow(whole + 8);
        for (int i = 0; i < whole; i++)
        {
            int from = Math.Min(i, count - 1);
            (b.X[i], b.Y[i], b.Z[i], b.Which[i]) = (x[from] + offset.X, y[from], z[from] + offset.Z, i);
        }
        for (int i = 0; i < whole; i += 8) Store(_slope.At(Load(b.X, i), Load(b.Y, i), Load(b.Z, i)), b.Slope, i);
        _walls.Fill(null, b.X, b.Y, b.Z, whole, seed, b.Walls, b.Edges);
        _plateaus.Begin(low, high, b.Points);
        Array.Clear(b.Known, 0, whole);
        AddMissing(b, whole, seed);
        for (int i = 0; i < count; i++) density[i] = (b.Low[i] + b.High[i]) * 0.5f;
    }

    private void Place(in SampleGrid grid, Buffers b)
    {
        int row = 0;
        for (int iz = 0; iz < grid.SizeZ; iz++)
        for (int iy = 0; iy < grid.SizeY; iy++, row += grid.SizeX)
        for (int ix = 0; ix < grid.SizeX; ix += 8)
        {
            var x = Vector256.ConvertToSingle(Vector256.Create(grid.StartX) + (Vector256.Create(ix) + Counting) * Vector256.Create(grid.Step));
            Vector256<float> y = Vector256.Create(grid.Y(iy)), z = Vector256.Create(grid.Z(iz));
            Store(x, b.X, row + ix);
            Store(y, b.Y, row + ix);
            Store(z, b.Z, row + ix);
            Store(_slope.At(x, y, z), b.Slope, row + ix);
        }
        Repeat(b.X, row);
        Repeat(b.Y, row);
        Repeat(b.Z, row);
        Repeat(b.Slope, row);
    }

    // Rounding may put a value a little outside the bounds worked out before it was known.
    private const float Tolerance = 1e-5f;

    private Vector256<float> Combine(Vector256<float> plateau, Vector256<float> turnedWalls, Vector256<float> walls, Vector256<float> roughness) =>
        SmoothMin(plateau, roughness - SmoothMin(turnedWalls, walls, _wallSmoothness), _smoothness);
    private Vector256<float> Lowest(Vector256<float> plateau, Vector256<float> turnedWalls, Vector256<float> walls) =>
        Combine(plateau, turnedWalls, walls, Vector256.Create(_roughnessLow)) - Vector256.Create(Tolerance);
    private Vector256<float> Highest(Vector256<float> plateau, Vector256<float> turnedWalls, Vector256<float> walls) =>
        Combine(plateau, turnedWalls, walls, Vector256.Create(_roughnessHigh)) + Vector256.Create(Tolerance);

    /// <summary>What the density can be, given only the walls.</summary>
    private void Bound(Buffers b, int count)
    {
        Vector256<float> turnedLow = Vector256.Create(_turnedWalls.Range.Lowest), turnedHigh = Vector256.Create(_turnedWalls.Range.Highest);
        for (int i = 0; i < count; i += 8)
        {
            Vector256<float> walls = Load(b.Walls, i), slope = Load(b.Slope, i);
            Store(Lowest(Load(b.PlateauLow, i), turnedHigh, walls) + slope, b.Low, i);
            Store(Highest(Load(b.PlateauHigh, i), turnedLow, walls) + slope, b.High, i);
        }
    }

    /// <summary>
    /// Finds the samples whose side is open, and for blocks also those that may or may not be near the surface
    /// (<see cref="TerrainGenerator.IsNearSurface"/>), which depends on the sample above too.
    /// </summary>
    private static int Open(Buffers b, in SampleGrid grid, DensityUse use)
    {
        int count = grid.Length, row = grid.SizeX;
        float share = NearShare(grid, use);
        for (int i = 0; i < count; i += 8)
        {
            Vector256<float> low = Load(b.Low, i), high = Load(b.High, i);
            var open = Vector256.LessThan(low, Vector256<float>.Zero) & Vector256.GreaterThanOrEqual(high, Vector256<float>.Zero);
            foreach (int at in new Lanes(open, i, count)) b.Wanted[at] = 1;
            if (share <= 0 || i + row >= count) continue;
            // The highest layer has none above it and compares with another one: at worst some samples too many.
            foreach (int at in new Lanes(MayBeNear(low, high, Load(b.Low, i + row), Load(b.High, i + row), share), i, count - row)) b.Wanted[at] = b.Wanted[at + row] = 1;
        }
        return Gather(b, count);
    }

    // Rock is near the surface where this times its density is at most the density above; not positive where that does not matter.
    private static float NearShare(in SampleGrid grid, DensityUse use) => use == DensityUse.Blocks ? 1 - grid.Step / TerrainGenerator.SurfaceDepthBlocks : 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> MayBeNear(Vector256<float> low, Vector256<float> high, Vector256<float> aboveLow, Vector256<float> aboveHigh, float share) =>
        Vector256.LessThan(low, Vector256<float>.Zero) & Vector256.LessThanOrEqual(Vector256.Create(share) * low, aboveHigh) & Vector256.GreaterThan(Vector256.Create(share) * high, aboveLow);

    /// <summary>Keeps those of the found samples that are open with what is known now (see <see cref="Open"/>).</summary>
    private static int StillOpen(Buffers b, int count, in SampleGrid grid, DensityUse use)
    {
        int kept = 0;
        float share = NearShare(grid, use);
        Vector256<int> row = Vector256.Create(grid.SizeX), last = Vector256.Create(grid.Length - 1);
        for (int i = 0; i < count; i += 8)
        {
            var at = Load(b.Which, i);
            Vector256<float> low = Pick(b.Low, at), high = Pick(b.High, at);
            var open = Vector256.LessThan(low, Vector256<float>.Zero) & Vector256.GreaterThanOrEqual(high, Vector256<float>.Zero);
            if (share > 0)
            {
                Vector256<int> above = Vector256.MinNative(at + row, last), below = Vector256.MaxNative(at - row, Vector256<int>.Zero);
                open |= MayBeNear(low, high, Pick(b.Low, above), Pick(b.High, above), share) | MayBeNear(Pick(b.Low, below), Pick(b.High, below), low, high, share);
            }
            uint rest = open.ExtractMostSignificantBits();
            if (count - i < 8) rest &= (1u << count - i) - 1;
            for (; rest != 0; rest &= rest - 1) b.Which[kept++] = at[BitOperations.TrailingZeroCount(rest)];
        }
        return kept;
    }

    /// <summary>Finds the samples next to one on the other side of the surface: their values place it between them.</summary>
    private static int Crossings(Buffers b, in SampleGrid grid)
    {
        int count = grid.Length, row = grid.SizeX, plane = row * grid.SizeY;
        for (int i = 0; i < count; i += 8)
        {
            var solid = Load(b.Low, i);
            foreach (int at in Changes(1)) if ((at + 1) % row != 0) b.Wanted[at] = b.Wanted[at + 1] = 1;
            foreach (int at in Changes(row)) if (at % plane + row < plane) b.Wanted[at] = b.Wanted[at + row] = 1;
            foreach (int at in Changes(plane)) b.Wanted[at] = b.Wanted[at + plane] = 1;

            // The sign bit alone tells the sides apart once all are settled.
            Lanes Changes(int next) => i + next >= count ? default : new(solid ^ Load(b.Low, i + next), i, count - next);
        }
        return Gather(b, count);
    }

    private static int Gather(Buffers b, int count)
    {
        int found = 0;
        ref byte wanted = ref b.Wanted[0];
        for (int i = 0; i < count; i += 8)
        {
            ref ulong eight = ref Unsafe.As<byte, ulong>(ref Unsafe.Add(ref wanted, i));
            if (eight == 0) continue;
            for (ulong rest = eight; rest != 0; rest &= rest - 1) b.Which[found++] = i + (BitOperations.TrailingZeroCount(rest) >> 3);
            eight = 0;
        }
        return found;
    }

    /// <summary>Gets the chosen samples all noises that they do not have yet.</summary>
    private void AddMissing(Buffers b, int count, int seed)
    {
        for (var next = Known.TurnedWalls; next <= Known.All; next++)
        {
            int missing = 0;
            for (int i = 0; i < count; i++)
            {
                int at = b.Which[i];
                b.Missing[missing] = at;
                missing += b.Known[at] < next ? 1 : 0;
            }
            Add(b, b.Missing, missing, next, seed);
        }
    }

    /// <summary>Gets some samples the next noise, and with it closer bounds.</summary>
    private void Add(Buffers b, int[] list, int count, Known next, int seed)
    {
        if (count == 0) return;
        for (int i = count; (i & 7) != 0; i++) list[i] = list[count - 1];
        int whole = count + 7 & ~7;
        for (int i = 0; i < whole; i += 8)
        {
            var at = Load(list, i);
            Vector256<float> x = Pick(b.X, at), y = Pick(b.Y, at), z = Pick(b.Z, at);
            if (next == Known.TurnedWalls)
            {
                // "Domain Rotate Plane", improving XZ planes.
                Vector256<float> xz = x + z, side = xz * Vector256.Create(-0.211324865405187f), up = y * Vector256.Create(0.577350269189626f);
                (x, y, z) = (x + side - up, up + xz * Vector256.Create(0.577350269189626f), z + side - up);
            }
            Store(x, b.SomeX, i);
            Store(y, b.SomeY, i);
            Store(z, b.SomeZ, i);
        }
        if (next == Known.TurnedWalls) _turnedWalls.Fill(null, b.SomeX, b.SomeY, b.SomeZ, whole, unchecked(seed + _turnedSeed), b.Values, b.Edges);
        else if (next == Known.Plateaus) _plateaus.Fill(b.SomeX, b.SomeY, b.SomeZ, whole, seed, b.Values, b.Points);

        for (int i = 0; i < whole; i += 8)
        {
            var at = Load(list, i);
            Vector256<float> walls = Pick(b.Walls, at), slope = Pick(b.Slope, at), low, high;
            if (next == Known.TurnedWalls)
            {
                var turned = Load(b.Values, i);
                (low, high) = (Lowest(Pick(b.PlateauLow, at), turned, walls), Highest(Pick(b.PlateauHigh, at), turned, walls));
                Spread(turned, b.TurnedWalls, list, i);
            }
            else if (next == Known.Plateaus)
            {
                var plateaus = Load(b.Values, i);
                var turned = Pick(b.TurnedWalls, at);
                (low, high) = (Lowest(plateaus, turned, walls), Highest(plateaus, turned, walls));
                Spread(plateaus, b.Plateaus, list, i);
            }
            else
            {
                var roughness = _roughness.At(Load(b.SomeX, i), Load(b.SomeY, i), Load(b.SomeZ, i), seed) * Vector256.Create(_roughnessFactor);
                low = high = Combine(Pick(b.Plateaus, at), Pick(b.TurnedWalls, at), walls, roughness);
            }
            Spread(low + slope, b.Low, list, i);
            Spread(high + slope, b.High, list, i);
        }
        for (int i = 0; i < count; i++) b.Known[list[i]] = next;
    }
}
