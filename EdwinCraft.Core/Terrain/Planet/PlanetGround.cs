using System.Buffers;
using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// The ground of a planet as a density, in blocks above it: the heights of the <see cref="PlanetAtlas"/> with hills too
/// small for the map, and on steep land rock that the world graph shapes in all three dimensions, with overhangs. Only a
/// small part of a planet is that steep, so everywhere else the ground costs one height per column.
/// Every level of detail and every single question get the same ground. Thread safe.
/// </summary>
/// <param name="graph">Fills a grid with the world graph, which reaches from about -1 to 1. Asked anew every time, since the graph can be edited while playing.</param>
/// <param name="graphAt">The same for single places.</param>
/// <param name="paths">Whether the roads and trails of the map are there.</param>
internal sealed class PlanetGround(PlanetAtlas atlas, PlanetGround.FillGrid graph, PlanetGround.FillPlaces graphAt, bool paths = true)
{
    public delegate void FillGrid(Span<float> values, int startX, int startY, int startZ, int step, int sizeX, int sizeY, int sizeZ);
    public delegate void FillPlaces(Span<float> values, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z);

    /// <summary>Nobody digs deeper: below lies the mantle.</summary>
    public const int Mantle = -384;
    /// <summary>
    /// The surface of the sea in the caves. They are dry above it, whatever the height of the seas under the sky, and widen
    /// into halls around it. It has a bottom, <see cref="UndergroundSeaBottom"/>, with solid rock below down to
    /// <see cref="UndergroundSeaBed"/>; the caves under that are dry again, and from <see cref="UndergroundLava"/> on full of lava.
    /// </summary>
    public const int UndergroundSea = -72;
    public const int UndergroundSeaBottom = -104, UndergroundSeaBed = -116, UndergroundLava = -144;
    /// <summary>Nobody builds higher. Peaks end near y 500; the space between is for clouds and floating islands.</summary>
    public const int Ceiling = 700;

    /// <summary>From this slope on, in blocks up per block, the graph begins to shape the rock; from the second one on it does fully.</summary>
    public const float RockFrom = 0.38f, RockFull = 0.63f;
    /// <summary>How far, in blocks, a graph value of 1 moves the surface.</summary>
    public const float RockStrength = 20;
    // Whatever graph someone tries, the ground stays near the map.
    private const float MostGraph = 1.25f, Reach = RockStrength * MostGraph;
    // The graph is asked every so many blocks. Nobody sees the difference, and it is most of the work.
    private const int Coarse = 4;
    private const int CoarsestArch = 8;

    // The hills end where the land does, so they move no coast.
    private const float FlatHills = 1.2f, SteepHills = 13, SteepRidges = 9, SteepRock = 5, HillsFrom = 0.12f, HillsFull = 0.52f, CoastHeight = 6;
    private const int HillLength = 128;
    /// <summary>A river vanishes below the way down through a gate where that lies so much higher.</summary>
    private const float OverRiver = 3.5f;


    /// <summary>The columns of a chunk; those above and below it share them.</summary>
    private sealed class Columns(int x, int z, int step, int sizeX, int sizeZ)
    {
        public readonly float[] Height = new float[sizeX * sizeZ];
        /// <summary>How much the graph counts, 0..1.</summary>
        public readonly float[] Rock = new float[sizeX * sizeZ];
        /// <summary>The ground, or the water that stands on it.</summary>
        public float[] Surface = [];
        /// <summary>Up to where water stands; empty where there are no rivers and lakes.</summary>
        public int[] Water = [];
        /// <summary>The height of the water next to a column that lies dry, or <see cref="PlanetWater.None"/>; empty where there is none.</summary>
        public int[] Beside = [];
        /// <summary>Whether beds and banks lie here, which caves must not open.</summary>
        public bool AnyBank;
        /// <summary>The lowest height at which there is no water and no bridge.</summary>
        public int HighestWater = PlanetWater.None;
        /// <summary>Which columns are paved; empty where none is.</summary>
        public bool[] Paved = [];
        /// <summary>The floating islands above; empty where there are none.</summary>
        public (float Low, float High)[] Islands = [];
        /// <summary>The arches of rock above; empty where there are none.</summary>
        public (float Low, float High)[] Arches = [];
        public float HighestArch = float.MinValue;
        public float Lowest = float.MaxValue, Highest = float.MinValue;
        /// <summary>See <see cref="HalfStepsIn"/>; null until someone asks.</summary>
        public int[]? HalfSteps;
        public float LowestIsland = float.MaxValue, HighestIsland = float.MinValue;
        public bool AnyRock;
        public bool Is(int otherX, int otherZ, int otherStep, int otherSizeX, int otherSizeZ) =>
            (x, z, step, sizeX, sizeZ) == (otherX, otherZ, otherStep, otherSizeX, otherSizeZ);
    }

    // A new entry takes the place of an old one. At most about 5 MB.
    private readonly Columns?[] _columns = new Columns?[2048];

    private readonly PlanetWater _water = new(atlas);
    private readonly PlanetPaths? _paths = paths ? new PlanetPaths(atlas, (x, z) => Natural(atlas, x, z).Height) : null;

    /// <summary>What is known about a column.</summary>
    /// <param name="Height">The ground before the graph shapes it.</param>
    /// <param name="Rock">How much the graph counts, 0..1.</param>
    /// <param name="Water">Up to where a river or lake stands, or <see cref="PlanetWater.None"/>.</param>
    /// <param name="Bank">Whether it may be bed, bank or path, which no cave may open.</param>
    /// <param name="Paved">Whether a path runs here; over water it is a bridge.</param>
    /// <param name="Arch">The rock that hangs above the ground, as of a floating island.</param>
    private readonly record struct Column(float Height, float Rock, int Water, bool Bank, bool Paved, (float Low, float High) Arch, int Beside = PlanetWater.None);

    private Columns ColumnsAt(int startX, int startZ, int step, int sizeX, int sizeZ)
    {
        ref var slot = ref _columns[(uint)HashCode.Combine(startX, startZ, step, sizeX) % (uint)_columns.Length];
        if (Volatile.Read(ref slot) is { } known && known.Is(startX, startZ, step, sizeX, sizeZ)) return known;
        var made = new Columns(startX, startZ, step, sizeX, sizeZ);
        if (atlas.Islands.Meets(startX, startZ, Math.Max(sizeX, sizeZ) * step)) made.Islands = new (float, float)[sizeX * sizeZ];
        for (int z = 0, i = 0; z < sizeZ; z++)
        for (int x = 0; x < sizeX; x++, i++)
        {
            var (height, rock, water, bank, paved, arch, beside) = ColumnAt(startX + x * step, startZ + z * step);
            // Coarse levels would show a cave as a slit in the rock above it.
            if (step > CoarsestArch && arch.High - arch.Low > arch.Low - height) (height, water) = (arch.High, PlanetWater.None);
            (made.Height[i], made.Rock[i]) = (height, rock);
            // The bottom of the sea and its coast, too.
            made.AnyBank |= bank || height < CoastHeight + 2;
            // Smooth levels are too coarse for one.
            if (arch.Low < arch.High && step <= CoarsestArch)
            {
                if (made.Arches.Length == 0)
                {
                    made.Arches = new (float, float)[sizeX * sizeZ];
                    Array.Fill(made.Arches, PlanetIslands.None);
                }
                made.Arches[i] = arch;
                made.HighestArch = MathF.Max(made.HighestArch, arch.High);
            }
            if (made.Islands.Length > 0)
            {
                var island = atlas.Islands.At(startX + x * step, startZ + z * step);
                // Smooth levels look for it only every few blocks and would lose a thin one, but not the trees on it.
                if (step > 8 && island.Low < island.High) island.Low = MathF.Min(island.Low, island.High - 1.2f * step);
                made.Islands[i] = island;
                if (island.Low < island.High) (made.LowestIsland, made.HighestIsland) = (MathF.Min(made.LowestIsland, island.Low), MathF.Max(made.HighestIsland, island.High));
            }
            if (beside != PlanetWater.None)
            {
                if (made.Beside.Length == 0)
                {
                    made.Beside = new int[sizeX * sizeZ];
                    Array.Fill(made.Beside, PlanetWater.None);
                }
                made.Beside[i] = beside;
            }
            if (water != PlanetWater.None)
            {
                if (made.Water.Length == 0)
                {
                    made.Water = new int[sizeX * sizeZ];
                    Array.Fill(made.Water, PlanetWater.None);
                }
                made.Water[i] = water;
                made.HighestWater = Math.Max(made.HighestWater, paved ? water + 1 : water);
            }
            if (paved)
            {
                if (made.Paved.Length == 0) made.Paved = new bool[sizeX * sizeZ];
                made.Paved[i] = true;
            }
            made.Lowest = MathF.Min(made.Lowest, height);
            made.Highest = MathF.Max(made.Highest, height);
            made.AnyRock |= rock > 0;
        }
        made.Surface = made.Water.Length == 0 ? made.Height : [.. made.Height.Zip(made.Water, (ground, water) => MathF.Max(ground, water))];
        Volatile.Write(ref slot, made);
        return made;
    }

    private Column ColumnAt(float x, float z)
    {
        var natural = Natural(atlas, x, z);
        var (height, rock) = (natural.Height, natural.Rock);
        bool path = _paths?.IsNear(x, z) == true, paved = path && _paths!.Shape(x, z, ref height, ref rock);
        float road = height;
        // No water inside a rim, or one could swim through it.
        if (natural.Deep > PlanetRim.Grotto) return new Column(height, rock, PlanetWater.None, false, false, Above());
        // After the paths, so that they go down to the bank and over a bridge.
        bool bank = _water.IsNear(x, z);
        float hard = rock;
        int beside = PlanetWater.None, water = bank ? _water.Shape(x, z, ref height, ref rock, out beside) : PlanetWater.None;
        // The map knows nothing of the way down through a gate; a river on it would cut it in two.
        if (bank && natural.Gate > 0)
        {
            if (water == PlanetWater.None) height = MathF.Max(height, float.Lerp(height, road, natural.Gate));
            else if (natural.Gate >= 1 && road > water + OverRiver) (height, rock, water) = (road, hard, PlanetWater.None);
        }
        // Beside the mouth of a river a bank is hardly higher than the sea.
        if (paved && water == PlanetWater.None) height = MathF.Max(height, MathF.Min(road, PlanetPaths.LowestLevel));
        if (natural.Deep > 0)
        {
            // A river ends in a grotto there, whose ceiling comes down to the water. Its banks would be a way up.
            if (water == PlanetWater.None) return new Column(natural.Height, 0, water, false, false, Above());
            float ceiling = water + 7 * (1 - natural.Deep / PlanetRim.Grotto), top = natural.HasArch ? natural.High : natural.Height;
            // Where the cliff hangs over, its rock may already be higher.
            if (natural.HasArch) ceiling = MathF.Max(ceiling, natural.Low);
            return new Column(height, 0, water, true, paved, ceiling < top ? (ceiling, top) : PlanetIslands.None);
        }
        return new Column(height, rock, water, bank || path, paved, Above(), beside);

        (float, float) Above() => natural.HasArch ? (natural.Low, natural.High) : PlanetIslands.None;
    }

    /// <summary>The ground without rivers, lakes and paths, and how much the graph counts there.</summary>
    private static ReliefColumn Natural(PlanetAtlas atlas, float x, float z)
    {
        var (height, slope) = Smooth(atlas, x, z);
        float land = Math.Clamp(height / CoastHeight, 0, 1);
        if (land > 0)
        {
            float steep = Math.Clamp((slope - HillsFrom) / (HillsFull - HillsFrom), 0, 1);
            float hills = (FlatHills + SteepHills * steep) * Noise(HillLength, 31);
            if (steep > 0) hills += SteepRidges * steep * Noise(HillLength / 2, 32) + SteepRock * steep * steep * Noise(HillLength / 4, 33);
            height += land * hills;
        }
        float rock = Math.Clamp((slope - RockFrom) / (RockFull - RockFrom), 0, 1);
        var shaped = atlas.Relief.At(x, z, height);
        // The graph would open and close the ways of a rim, and make steps in its cliffs.
        return shaped with { Rock = shaped.Deep > 0 ? 0 : MathF.Max(rock, shaped.Rock) };

        float Noise(int length, int salt)
        {
            int period = atlas.Grid.Period;
            return PlanetNoise.Fractal((x + period / 2f) / period, (z + period / 2f) / period, period / length, 1, atlas.Seed + salt);
        }
    }

    /// <summary>The height of the map between its points and its slope, without the lift of the middle lands and both without edges (a cubic B-spline).</summary>
    private static (float Height, float Slope) Smooth(PlanetAtlas atlas, float x, float z)
    {
        var grid = atlas.Grid;
        float column = (x + grid.Period / 2f) / grid.Spacing - 0.5f, row = (z + grid.Period / 2f) / grid.Spacing - 0.5f;
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        Vector4 across = Weights(column - left), down = Weights(row - top);
        Vector4 acrossSlope = Slopes(column - left), downSlope = Slopes(row - top);
        float height = 0, alongX = 0, alongZ = 0;
        for (int j = 0; j < 4; j++)
        {
            var four = new Vector4(Known(-1), Known(0), Known(1), Known(2));
            float Known(int i) => Shore(atlas.UnliftedAt(grid.At(left + i, top + j - 1)));
            float here = Vector4.Dot(four, across);
            height += down[j] * here;
            alongX += down[j] * Vector4.Dot(four, acrossSlope);
            alongZ += downSlope[j] * here;
        }
        return (height, MathF.Sqrt(alongX * alongX + alongZ * alongZ) / grid.Spacing);

    }

    /// <summary>The slope of <see cref="Weights"/>.</summary>
    internal static Vector4 Slopes(float t)
    {
        float o = 1 - t;
        return new Vector4(-o * o, 3 * t * t - 4 * t, -3 * t * t + 2 * t + 1, t * t) / 2;
    }

    /// <summary>How much each of four points in a row counts for a place between the middle two of them.</summary>
    internal static Vector4 Weights(float t)
    {
        float o = 1 - t;
        return new Vector4(o * o * o, 3 * t * t * t - 6 * t * t + 4, -3 * t * t * t + 3 * t * t + 3 * t + 1, t * t * t) / 6;
    }

    // The map may lie a hair above or below the sea; blocks need a step.
    private static float Shore(float height) => height < 0 ? MathF.Min(height, -1.5f) : MathF.Max(height, 1.2f);

    /// <summary>The height of the highest block that may be ground in a column, and of the lowest that may be open above. Without the floating islands, on which nobody builds.</summary>
    public (int Lowest, int Highest) SpanAt(int x, int z)
    {
        var (height, rock, _, _, _, _, _) = ColumnAt(x, z);
        float reach = rock > 0 ? Reach : 1;
        return ((int)MathF.Floor(height - reach) - 1, (int)MathF.Ceiling(height + reach));
    }

    /// <summary>Up to which height a river or lake stands at a column; <see cref="PlanetWater.None"/> without one.</summary>
    public int WaterAt(int x, int z) => _water.IsNear(x, z) ? ColumnAt(x, z).Water : PlanetWater.None;

    /// <summary>The lower and upper side of the floating islands over a grid of columns, x fastest; empty where there is none.</summary>
    public ReadOnlySpan<(float Low, float High)> IslandsIn(int startX, int startZ, int step, int size) => ColumnsAt(startX, startZ, step, size, size).Islands;

    /// <summary>Whether a floating island, needle or arch may reach into a cube of blocks, where coarse samples could miss it.</summary>
    public bool MayFloatIn(int startX, int startY, int startZ, int size) => atlas.Islands.Meets(startX, startZ, size, startY, startY + size) || atlas.Relief.MayStandIn(startX, startY, startZ, size);

    /// <summary>Whether a column is a cliff or has an arch above it, where nothing grows.</summary>
    public bool IsCliff(int x, int z) => atlas.Relief.IsBare(x, z);

    /// <summary>How much higher than elsewhere the land around a chunk lies, as a whole number: what counts its depth from the sea does so from there.</summary>
    public int LiftIn(int startX, int startZ, int length) => atlas.IsLifted(atlas.Grid.PointAt(startX + length / 2, startZ + length / 2)) ? PlanetAtlas.MiddleLift : 0;

    /// <summary>The shape of the land.</summary>
    public PlanetRelief Relief => atlas.Relief;

    /// <summary>The floating islands.</summary>
    public PlanetIslands Islands => atlas.Islands;

    /// <summary>Whether water would be seen at a column from far away.</summary>
    public bool ShowsWater(float x, float z, float wider) => _water.IsNear(x, z) && _water.Shows(x, z, wider) && !atlas.Relief.IsRim(x, z);

    /// <summary>Whether a road or trail runs over a column, or at most <paramref name="wider"/> blocks beside it.</summary>
    public bool OnPath(float x, float z, float wider) => _paths?.IsOn(x, z, wider) == true;

    /// <summary>Which columns of a grid are paved, x fastest; empty where none is.</summary>
    public ReadOnlySpan<bool> PavedIn(int startX, int startZ, int step, int size) => ColumnsAt(startX, startZ, step, size, size).Paved;

    /// <summary>The same as <see cref="WaterAt"/> for a grid of columns, x fastest; empty where none has water.</summary>
    /// <param name="highest">The lowest height at which there is no water and no bridge.</param>
    public ReadOnlySpan<int> WaterIn(int startX, int startZ, int step, int size, out int highest)
    {
        var columns = ColumnsAt(startX, startZ, step, size, size);
        highest = columns.HighestWater;
        return columns.Water;
    }

    /// <summary>The height of the ground in a grid of columns with a bed or a bank, x fastest; empty where there is none.</summary>
    public ReadOnlySpan<float> BanksIn(int startX, int startZ, int step, int size)
    {
        var columns = ColumnsAt(startX, startZ, step, size, size);
        return columns.AnyBank ? columns.Height : default;
    }

    /// <summary>The height of the water next to each dry column of a grid, or <see cref="PlanetWater.None"/>, x fastest; empty where there is none. A cliff there may be much higher.</summary>
    public ReadOnlySpan<int> WaterBesideIn(int startX, int startZ, int step, int size) => ColumnsAt(startX, startZ, step, size, size).Beside;

    /// <summary>No half step in a column.</summary>
    public const int NoStep = int.MinValue;
    // So many blocks wide is a half step at most, so that flat land stays whole.
    private const int WidestHalfStep = 2;

    /// <summary>
    /// Where the ground goes up by a block, and really lies above the middle of that step, half a block fits on it: the
    /// height of the cell for it per column of a chunk, x fastest, or <see cref="NoStep"/>. Not where one would then have to
    /// climb more than a block from the other side, not in water, and not on rock the graph shapes: see <see cref="HalfStepsOnRock"/>.
    /// </summary>
    public ReadOnlySpan<int> HalfStepsIn(int startX, int startZ, int size)
    {
        var columns = ColumnsAt(startX, startZ, 1, size, size);
        if (Volatile.Read(ref columns.HalfSteps) is { } known) return known;
        int[] steps = new int[size * size];
        var heights = columns.Height;
        for (int z = 0, i = 0; z < size; z++)
        for (int x = 0; x < size; x++, i++)
        {
            float height = heights[i];
            // The first cell above the ground, whose middle lies outside of it.
            int cell = (int)MathF.Ceiling(height - 0.5f);
            steps[i] = NoStep;
            if (height <= cell || columns.Rock[i] > 0 || columns.Water.Length > 0 && columns.Water[i] != PlanetWater.None) continue;
            var (low, high) = Beside(heights, i, x, 1, size);
            var (low2, high2) = Beside(heights, i, z, size, size);
            float rise = MathF.Max(high, high2) - height;
            if (height + WidestHalfStep * rise > cell + 0.5f && MathF.Min(low, low2) > cell - 1) steps[i] = cell;
        }
        Volatile.Write(ref columns.HalfSteps, steps);
        return steps;
    }

    /// <summary>
    /// The same on rock the graph shapes, for a chunk whose density is known (one layer more in y): cells (index of the density) over
    /// solid ground with a higher block beside them. In the lowest layer nobody knows yet whether there is ground below. Null without any.
    /// </summary>
    public List<int>? HalfStepsOnRock(ReadOnlySpan<float> field, int startX, int startZ, int size)
    {
        var columns = ColumnsAt(startX, startZ, 1, size, size);
        if (!columns.AnyRock) return null;
        List<int>? steps = null;
        for (int z = 0, i = 0; z < size; z++, i += size)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++, i++)
        {
            float density = field[i];
            if (!(density >= 0 && density < 0.5f) || columns.Rock[z * size + x] <= 0 || y > 0 && field[i - size] >= 0) continue;
            if (columns.Water.Length > 0 && columns.Water[z * size + x] != PlanetWater.None) continue;
            var (low, high) = Beside(field, i, x, 1, size);
            var (low2, high2) = Beside(field, i, z, size * (size + 1), size);
            if (MathF.Min(low, low2) < 0 && MathF.Max(high, high2) < 1.5f) (steps ??= []).Add(i);
        }
        return steps;
    }

    // The values of the two neighbours in one direction, lower one first. Beside the chunk they are taken to go on as they do inside.
    private static (float Low, float High) Beside(ReadOnlySpan<float> values, int i, int at, int stride, int size)
    {
        float before = at > 0 ? values[i - stride] : 2 * values[i] - values[i + stride];
        float after = at < size - 1 ? values[i + stride] : 2 * values[i] - values[i - stride];
        return before < after ? (before, after) : (after, before);
    }

    /// <summary>Whether a cube of blocks holds no ground and no water of rivers and lakes.</summary>
    public bool IsAir(int startX, int startY, int startZ, int size)
    {
        var columns = ColumnsAt(startX, startZ, 1, size, size);
        return startY > columns.Highest + (columns.AnyRock ? Reach : 0) && startY >= columns.HighestWater && startY > columns.HighestArch
            && (startY > columns.HighestIsland || startY + size < columns.LowestIsland);
    }

    /// <summary>Fills a density grid, x fastest, then y.</summary>
    /// <param name="water">Whether rivers and lakes count as ground: far levels are too coarse for the bed below.</param>
    public void Fill(Span<float> field, int startX, int startY, int startZ, int step, int sizeX, int sizeY, int sizeZ, bool water = false)
    {
        var columns = ColumnsAt(startX, startZ, step, sizeX, sizeZ);
        FillGround(field, columns, startX, startY, startZ, step, sizeX, sizeY, sizeZ, water);
        Hang(field, columns.Islands, startY, step, sizeX, sizeY, sizeZ);
        Hang(field, columns.Arches, startY, step, sizeX, sizeY, sizeZ);
    }

    private static void Hang(Span<float> field, (float Low, float High)[] above, int startY, int step, int sizeX, int sizeY, int sizeZ)
    {
        if (above.Length == 0) return;
        for (int z = 0, i = 0; z < sizeZ; z++)
        for (int y = 0; y < sizeY; y++)
        for (int x = 0; x < sizeX; x++, i++)
            field[i] = MathF.Min(field[i], PlanetIslands.Density(above[z * sizeX + x], startY + y * step + 0.5f));
    }

    private void FillGround(Span<float> field, Columns columns, int startX, int startY, int startZ, int step, int sizeX, int sizeY, int sizeZ, bool water)
    {
        for (int z = 0, i = 0; z < sizeZ; z++)
        {
            var heights = (water ? columns.Surface : columns.Height).AsSpan(z * sizeX, sizeX);
            for (int y = 0; y < sizeY; y++, i += sizeX)
                Above(startY + y * step + 0.5f, heights, field.Slice(i, sizeX));
        }
        if (!columns.AnyRock || startY > columns.Highest + Reach || startY + (sizeY - 1) * step < columns.Lowest - Reach) return;

        // Sampled where it is needed on coarse levels, and between places all levels share on fine ones.
        bool between = step < Coarse || startX % Coarse != 0 || startY % Coarse != 0 || startZ % Coarse != 0;
        int spacing = between ? Coarse : step;
        int x0 = Down(startX), y0 = Down(startY), z0 = Down(startZ);
        int nx = Points(startX, x0, sizeX), ny = Points(startY, y0, sizeY), nz = Points(startZ, z0, sizeZ);
        int Down(int start) => between ? start & -Coarse : start;
        int Points(int start, int first, int size) => between ? (start + (size - 1) * step - first) / Coarse + 2 : size;
        float[] rented = ArrayPool<float>.Shared.Rent(nx * ny * nz);
        try
        {
            var values = rented.AsSpan(0, nx * ny * nz);
            graph(values, x0, y0, z0, spacing, nx, ny, nz);
            for (int z = 0, i = 0; z < sizeZ; z++)
            for (int y = 0; y < sizeY; y++)
            for (int x = 0; x < sizeX; x++, i++)
            {
                float rock = columns.Rock[z * sizeX + x];
                if (rock <= 0 || MathF.Abs(field[i]) >= Reach) continue;
                float value = between ? Between(values, startX + x * step - x0, startY + y * step - y0, startZ + z * step - z0) : values[i];
                field[i] = Shaped(field[i], rock, value);
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented);
        }

        float Between(ReadOnlySpan<float> values, int x, int y, int z)
        {
            int at = x / Coarse + (y / Coarse + z / Coarse * ny) * nx, slab = nx * ny;
            float fx = x % Coarse / (float)Coarse, fy = y % Coarse / (float)Coarse, fz = z % Coarse / (float)Coarse;
            return Mix(values[at], values[at + 1], values[at + nx], values[at + nx + 1],
                values[at + slab], values[at + slab + 1], values[at + slab + nx], values[at + slab + nx + 1], fx, fy, fz);
        }
    }

    private static void Above(float y, ReadOnlySpan<float> heights, Span<float> result)
    {
        int x = 0;
        for (var wide = new Vector<float>(y); x <= heights.Length - Vector<float>.Count; x += Vector<float>.Count)
            (wide - new Vector<float>(heights[x..])).CopyTo(result[x..]);
        for (; x < heights.Length; x++) result[x] = y - heights[x];
    }

    /// <summary>The density at single blocks. Questions about one column after the other cost the least.</summary>
    public void Sample(Span<float> result, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z)
    {
        SampleGround(result, x, y, z);
        var island = PlanetIslands.None;
        for (int i = 0; i < x.Length; i++)
        {
            if (i == 0 || x[i] != x[i - 1] || z[i] != z[i - 1]) island = atlas.Islands.At(x[i], z[i]);
            result[i] = MathF.Min(result[i], PlanetIslands.Density(island, y[i] + 0.5f));
        }
    }

    private void SampleGround(Span<float> result, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z)
    {
        List<(int Index, float Rock)>? open = null;
        List<(int Index, (float Low, float High) Arch)>? arches = null;
        Column column = default;
        for (int i = 0; i < x.Length; i++)
        {
            if (i == 0 || x[i] != x[i - 1] || z[i] != z[i - 1]) column = ColumnAt(x[i], z[i]);
            result[i] = y[i] + 0.5f - column.Height;
            if (column.Rock > 0 && MathF.Abs(result[i]) < Reach) (open ??= []).Add((i, column.Rock));
            if (column.Arch.Low < column.Arch.High) (arches ??= []).Add((i, column.Arch));
        }
        if (open is not null) ShapeRock(result, x, y, z, open);
        // After the rock, as in Fill.
        if (arches is not null) foreach (var (i, arch) in arches) result[i] = MathF.Min(result[i], PlanetIslands.Density(arch, y[i] + 0.5f));
    }

    private void ShapeRock(Span<float> result, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z, List<(int Index, float Rock)> open)
    {
        const int corners = 8;

        int count = open.Count * corners;
        float[] rented = ArrayPool<float>.Shared.Rent(count * 4);
        try
        {
            Span<float> cx = rented.AsSpan(0, count), cy = rented.AsSpan(count, count), cz = rented.AsSpan(2 * count, count), values = rented.AsSpan(3 * count, count);
            for (int n = 0; n < count; n++)
            {
                int i = open[n / corners].Index;
                cx[n] = Down(x[i]) + (n & 1) * Coarse;
                cy[n] = Down(y[i]) + (n >> 1 & 1) * Coarse;
                cz[n] = Down(z[i]) + (n >> 2 & 1) * Coarse;
            }
            graphAt(values, cx, cy, cz);
            for (int n = 0; n < open.Count; n++)
            {
                var (i, rock) = open[n];
                var v = values.Slice(n * corners, corners);
                result[i] = Shaped(result[i], rock, Mix(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7],
                    (x[i] - Down(x[i])) / Coarse, (y[i] - Down(y[i])) / Coarse, (z[i] - Down(z[i])) / Coarse));
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented);
        }

        static float Down(float block) => MathF.Floor(block / Coarse) * Coarse;
    }

    // NaN, which a graph can give, counts as nothing.
    private static float Shaped(float density, float rock, float value) =>
        float.IsNaN(value) ? density : density + rock * RockStrength * Math.Clamp(value, -MostGraph, MostGraph);

    private static float Mix(float a, float b, float c, float d, float e, float f, float g, float h, float x, float y, float z)
    {
        float near = a + (b - a) * x, nearTop = c + (d - c) * x, far = e + (f - e) * x, farTop = g + (h - g) * x;
        near += (nearTop - near) * y;
        far += (farTop - far) * y;
        return near + (far - near) * z;
    }
}
