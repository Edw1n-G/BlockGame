namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// A square grid of points over a whole wrap-around planet: which point is beside which, and how far apart they are.
/// A point is one number, row by row. Row 0 lies on the northern border of the map, which is also the southern one.
/// </summary>
public sealed class PlanetGrid
{
    /// <summary>The eight directions, clockwise from east on a map whose rows go south.</summary>
    private static readonly int[] StepX = [1, 1, 0, -1, -1, -1, 0, 1], StepZ = [0, 1, 1, 1, 0, -1, -1, -1];
    private const float Diagonal = 1.41421356f;

    private readonly int _mask, _shift;

    /// <param name="size">Points along one side, a power of two.</param>
    /// <param name="period">Blocks around the planet.</param>
    public PlanetGrid(int size, int period)
    {
        if (size < 4 || !int.IsPow2(size)) throw new ArgumentOutOfRangeException(nameof(size), "The grid needs a power of two.");
        ArgumentOutOfRangeException.ThrowIfLessThan(period, size);
        (Size, Period, _mask, _shift) = (size, period, size - 1, int.Log2(size));
    }

    public int Size { get; }
    public int Period { get; }
    public int Count => Size * Size;
    /// <summary>Blocks between two points.</summary>
    public float Spacing => Period / (float)Size;

    public int At(int column, int row) => ((row & _mask) << _shift) | (column & _mask);
    public int Column(int point) => point & _mask;
    public int Row(int point) => point >> _shift;

    /// <summary>The point beside another, in one of the eight directions; odd ones are diagonal.</summary>
    public int Next(int point, int direction) => At(Column(point) + StepX[direction], Row(point) + StepZ[direction]);
    public int Offset(int point, int columns, int rows) => At(Column(point) + columns, Row(point) + rows);

    /// <summary>Blocks from a point to its neighbour in a direction.</summary>
    public float Step(int direction) => (direction & 1) == 0 ? Spacing : Spacing * Diagonal;

    /// <summary>The way from one point to another, the short way around the planet, in points.</summary>
    public (int Columns, int Rows) Way(int from, int to) => (Short(Column(to) - Column(from)), Short(Row(to) - Row(from)));

    private int Short(int steps)
    {
        steps &= _mask;
        return steps > Size / 2 ? steps - Size : steps;
    }

    /// <summary>Blocks between two points.</summary>
    public float Distance(int a, int b)
    {
        var (x, z) = Way(a, b);
        return MathF.Sqrt((float)x * x + (float)z * z) * Spacing;
    }

    /// <summary>The place of a point in the world, whose middle is block 0, 0.</summary>
    public (int X, int Z) Block(int point) => (BlockOf(Column(point)), BlockOf(Row(point)));
    private int BlockOf(int index) => (int)((index + 0.5f) * Spacing) - Period / 2;

    /// <summary>The point nearest to a block.</summary>
    public int PointAt(float x, float z) =>
        At((int)MathF.Floor((x + Period / 2f) / Spacing), (int)MathF.Floor((z + Period / 2f) / Spacing));

    /// <summary>A value between the points around a block, by their distance.</summary>
    public float Sample(float[] values, float x, float z) =>
        Between(values, (x + Period / 2f) / Spacing - 0.5f, (z + Period / 2f) / Spacing - 0.5f);

    /// <summary>A value between four points; <paramref name="column"/> and <paramref name="row"/> count points.</summary>
    public float Between(float[] values, float column, float row)
    {
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        float right = column - left, down = row - top;
        float upper = values[At(left, top)] * (1 - right) + values[At(left + 1, top)] * right;
        float lower = values[At(left, top + 1)] * (1 - right) + values[At(left + 1, top + 1)] * right;
        return upper * (1 - down) + lower * down;
    }

    /// <summary>The distance from the equator, which runs through the middle of the map: 0 there, 90 on its northern and southern border.</summary>
    public float Latitude(float row) => MathF.Abs((row + 0.5f) / Size - 0.5f) * 180;

    /// <summary>Runs an action for every point, on all cores. It may write only to its own point.</summary>
    public void ForEach(Action<int> action) => Parallel.For(0, Size, row =>
    {
        for (int point = row << _shift, end = point + Size; point < end; point++) action(point);
    });
}
