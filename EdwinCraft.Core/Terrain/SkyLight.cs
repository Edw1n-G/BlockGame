using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// How much light of the sky gets to each cell of a cube, the same rule for cells of any size: what has nothing but air
/// above it is fully lit; a roof darkens what is below, the less the higher it is and the farther one can see out at its
/// sides (<see cref="LightSides"/>). From there light spreads through open cells and loses a fifteenth per block. Rock
/// more than <see cref="Range"/> blocks away counts for nothing, so light depends on the terrain alone, never on where the
/// cube lies. One thread at a time.
/// </summary>
public sealed class SkyLight
{
    /// <summary>Cells per axis of the cube.</summary>
    public const int Size = 128;
    /// <summary>Blocks around a place in which rock counts.</summary>
    public const int Range = 256;
    /// <summary>The level of full light, and what a block of way takes.</summary>
    public const int Full = 60, LossPerBlock = 4;

    /// <summary>
    /// How bright overhangs are: the share of the slanted ways up that has to be free for full light. Smaller is brighter.
    /// A way counts from <see cref="Closed"/> blocks on, which is more than most caves are wide, and fully from <see cref="Range"/> on.
    /// </summary>
    public const float SidesForFullLight = 0.4f;
    public const int Closed = 64;
    /// <summary>
    /// Blocks from ground to roof from which on light from the sides starts to count and counts in full. Rooms and tunnels
    /// are lower; they only have what spreads in through their openings.
    /// </summary>
    public const int LowRoof = 8, HighRoof = 24;

    // Slanted ways up, one cell higher with each step; the last four are flatter.
    private static ReadOnlySpan<sbyte> StepsX => [1, -1, 0, 0, 1, 1, -1, -1, 2, -2, 0, 0];
    private static ReadOnlySpan<sbyte> StepsZ => [0, 0, 1, -1, 1, -1, 1, -1, 0, 0, 2, -2];

    private readonly int _cellSize, _loss;
    private readonly byte[] _byHeight = new byte[Range + 1];
    // Per column of the cube how many blocks are open above the cell that comes next.
    private readonly int[] _above = new int[Size * Size];
    private readonly List<int>[] _waiting = [.. Enumerable.Range(0, Full + 1).Select(_ => new List<int>())];

    /// <summary>Light by cell, x first, then y, then z; 0 where a cell is solid.</summary>
    public byte[] Levels { get; } = new byte[Size * Size * Size];
    /// <summary>
    /// For cells light passes 1 and the free blocks above, up to <see cref="HighRoof"/>, or once <see cref="LightSides()"/> has
    /// run, those from ground to roof; 0 for solid ones. The outermost layer has none, which saves asking whether a neighbour
    /// is still inside.
    /// </summary>
    public byte[] Open { get; } = new byte[Size * Size * Size];

    /// <param name="cellSize">Blocks per cell and axis.</param>
    public SkyLight(int cellSize)
    {
        _cellSize = cellSize;
        _loss = LossPerBlock * cellSize;
        for (int i = 0; i <= Range; i++)
        {
            float height = (float)i / Range;
            _byHeight[i] = (byte)MathF.Round(Full * height * height * (3 - 2 * height));
        }
    }

    public static int Index(int x, int y, int z) => (z * Size + y) * Size + x;

    /// <summary>Starts over, <see cref="Range"/> blocks above the cube, with the open sky above that.</summary>
    public void Clear()
    {
        Array.Clear(Levels);
        Array.Clear(Open);
        Array.Fill(_above, Range);
    }

    /// <summary>The next cell down a column. Every column is told from the top down, beginning above the cube.</summary>
    /// <param name="y">From <see cref="Size"/> on it lies above the cube and only shades what is below.</param>
    public void Add(int x, int y, int z, bool open)
    {
        ref int above = ref _above[z * Size + x];
        if (!open)
        {
            above = 0;
            return;
        }
        if (y is > 0 and < Size - 1 && x is > 0 and < Size - 1 && z is > 0 and < Size - 1)
        {
            int cell = Index(x, y, z);
            Open[cell] = (byte)(1 + Math.Min(above, HighRoof));
            Levels[cell] = _byHeight[above];
        }
        above = Math.Min(above + _cellSize, Range);
    }

    /// <summary>
    /// Lights cells from which one sees far on slanted ways up: open overhangs, but not closed caves. For large cells. What
    /// lies outside the cube counts as open, so this is only right for places <see cref="Range"/> blocks within it.
    /// </summary>
    public void LightSides()
    {
        MeasureRooms();
        // Layers of cells with a border of two around them, where everything is free.
        const int width = Size + 4;
        int ways = StepsX.Length;
        ushort[] open = new ushort[width * width], openAbove = new ushort[width * width];
        ushort[][] free = new ushort[ways][], freeAbove = new ushort[ways][];
        Array.Fill(openAbove, ushort.MaxValue);
        Array.Fill(open, ushort.MaxValue);
        for (int way = 0; way < ways; way++)
        {
            free[way] = new ushort[width * width];
            freeAbove[way] = new ushort[width * width];
            Array.Fill(free[way], (ushort)Range);
            Array.Fill(freeAbove[way], (ushort)Range);
        }
        Span<ushort> sums = stackalloc ushort[Size];
        float share = 1 / (SidesForFullLight * ways * (Range - Closed));
        for (int y = Size - 2; y > 0; y--)
        {
            for (int z = 1; z < Size - 1; z++)
            for (int x = 1; x < Size - 1; x++)
                open[(z + 2) * width + x + 2] = Open[Index(x, y, z)] != 0 ? ushort.MaxValue : (ushort)0;
            for (int z = 1; z < Size - 1; z++)
            {
                sums.Clear();
                int row = (z + 2) * width + 2;
                for (int way = 0; way < ways; way++)
                {
                    var (dx, dz) = (StepsX[way], StepsZ[way]);
                    bool flat = Math.Abs(dx) == 2 || Math.Abs(dz) == 2;
                    ushort length = (ushort)MathF.Round(_cellSize * MathF.Sqrt(dx * dx + dz * dz + 1));
                    // The cell between two steps has to be free as well, or light would slip through between two that touch at an edge.
                    AddWay(sums, open.AsSpan(row, Size), flat ? open.AsSpan(row + dz / 2 * width + dx / 2, Size) : openAbove.AsSpan(row, Size),
                        freeAbove[way].AsSpan(row + dz * width + dx, Size), free[way].AsSpan(row, Size), length);
                }
                for (int x = 1; x < Size - 1; x++)
                {
                    int cell = Index(x, y, z);
                    if (Open[cell] == 0) continue;
                    // The shader squares light, so this makes brightness follow the share of free ways.
                    float light = MathF.Sqrt(MathF.Min(sums[x] * share, 1)) * RoomShare(cell);
                    Levels[cell] = Math.Max(Levels[cell], (byte)(light * Full));
                }
            }
            (open, openAbove) = (openAbove, open);
            (free, freeAbove) = (freeAbove, free);
        }
    }

    private void MeasureRooms()
    {
        Span<int> below = stackalloc int[Size];
        for (int z = 1; z < Size - 1; z++)
        {
            below.Clear();
            for (int y = 1; y < Size - 1; y++)
            for (int x = 1; x < Size - 1; x++)
            {
                int cell = Index(x, y, z);
                below[x] = Open[cell] == 0 ? 0 : below[x] + _cellSize;
                if (Open[cell] != 0) Open[cell] = (byte)(1 + Math.Min(Open[cell] - 1 + below[x], HighRoof));
            }
        }
    }

    // How much of the light from the sides counts, 0 to 1.
    private float RoomShare(int cell) => Math.Max(Open[cell] - 1 - LowRoof, 0) / (float)(HighRoof - LowRoof);

    // How far one sees from each cell of a row is how far one sees from the next cell on the way, and the step there.
    private static void AddWay(Span<ushort> sums, ReadOnlySpan<ushort> open, ReadOnlySpan<ushort> between, ReadOnlySpan<ushort> next, Span<ushort> free, ushort length)
    {
        Vector<ushort> step = new(length), range = new(Range), closed = new(Closed);
        // The number of cells is a multiple of every vector's length.
        for (int x = 0; x < Size; x += Vector<ushort>.Count)
        {
            var far = Vector.Min(new Vector<ushort>(next[x..]) + step, range) & new Vector<ushort>(open[x..]) & new Vector<ushort>(between[x..]);
            far.CopyTo(free[x..]);
            (new Vector<ushort>(sums[x..]) + Vector.Max(far, closed) - closed).CopyTo(sums[x..]);
        }
    }

    /// <summary>Takes light from the sides from a cube with larger cells, where the roof is high enough.</summary>
    /// <param name="cells">Light in (<see cref="Size"/> / <paramref name="scale"/> + 2)³ large cells: this cube's and one more on every side.</param>
    /// <param name="scale">Cells of this cube to one of those, per axis.</param>
    public void LightSides(ReadOnlySpan<byte> cells, int scale)
    {
        MeasureRooms();
        int count = Size / scale + 2;
        Span<float> line = stackalloc float[count];
        for (int z = 1; z < Size - 1; z++)
        for (int y = 1; y < Size - 1; y++)
        {
            var ((y0, fy), (z0, fz)) = (Between(y), Between(z));
            int row = (z0 * count + y0) * count;
            for (int i = 0; i < count; i++)
                line[i] = (1 - fz) * ((1 - fy) * cells[row + i] + fy * cells[row + count + i])
                    + fz * ((1 - fy) * cells[row + count * count + i] + fy * cells[row + count * count + count + i]);
            for (int x = 1; x < Size - 1; x++)
            {
                int cell = Index(x, y, z);
                if (Open[cell] <= 1 + LowRoof || Levels[cell] == Full) continue;
                var (x0, fx) = Between(x);
                float light = (line[x0] + fx * (line[x0 + 1] - line[x0])) * RoomShare(cell);
                Levels[cell] = Math.Max(Levels[cell], (byte)light);
            }
        }

        // The large cell whose middle lies before the middle of a small one, and how far it is on the way to the next.
        (int, float) Between(int at)
        {
            float place = (at + 0.5f) / scale + 0.5f;
            return ((int)place, place - (int)place);
        }
    }

    /// <summary>Lets the light spread once all cells are told.</summary>
    public void Spread()
    {
        if (_loss >= Full) return;
        for (int i = Size * Size; i < Levels.Length - Size * Size; i++)
        {
            int next = Levels[i] - _loss;
            if (next > 0 && (Takes(i - 1, next) || Takes(i + 1, next) || Takes(i - Size, next) || Takes(i + Size, next) || Takes(i - Size * Size, next) || Takes(i + Size * Size, next)))
                _waiting[next + _loss].Add(i);
        }
        // From bright to dark, so nearly every cell gets its final level the first time it is reached.
        for (int level = Full; level > _loss; level--)
        {
            int next = level - _loss;
            foreach (int cell in _waiting[level])
            {
                if (Levels[cell] > level) continue; // Reached again by something brighter.
                Visit(cell - 1); Visit(cell + 1);
                Visit(cell - Size); Visit(cell + Size);
                Visit(cell - Size * Size); Visit(cell + Size * Size);
            }
            _waiting[level].Clear();

            void Visit(int cell)
            {
                if (!Takes(cell, next)) return;
                Levels[cell] = (byte)next;
                if (next > _loss) _waiting[next].Add(cell);
            }
        }
    }

    private bool Takes(int cell, int level) => Levels[cell] < level && Open[cell] != 0;

    /// <summary>
    /// Gives solid cells the average light of the open ones around them. A surface within a large cell then has the light
    /// in front of it, whether more or less than half of the cell is solid.
    /// </summary>
    public void LightSurfaces()
    {
        for (int z = 1; z < Size - 1; z++)
        for (int y = 1; y < Size - 1; y++)
        for (int x = 1; x < Size - 1; x++)
        {
            int cell = Index(x, y, z);
            if (Open[cell] != 0) continue;
            int sum = 0, count = 0;
            for (int dz = -Size * Size; dz <= Size * Size; dz += Size * Size)
            for (int dy = -Size; dy <= Size; dy += Size)
            for (int near = cell + dz + dy - 1, last = near + 2; near <= last; near++)
            {
                // Solid cells are left out, also those that have got their light already.
                if (Open[near] == 0) continue;
                sum += Levels[near];
                count++;
            }
            if (count > 0) Levels[cell] = (byte)(sum / count);
        }
    }
}
