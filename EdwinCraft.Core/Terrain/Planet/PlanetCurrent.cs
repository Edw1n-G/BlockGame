using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// Which way and how fast the rivers and lakes of a planet move, for everything that swims and for the picture of the
/// water. Read from the map once, two bytes per point, so it can go to the graphics card as it is. Thread safe.
/// </summary>
public sealed class PlanetCurrent
{
    /// <summary>The speed in blocks per second that a value of 1 (127) stands for.</summary>
    public const float Fastest = 4;
    // The water is wider than the points of the map; so many points around them know its way too.
    private const int Beyond = 2;

    private readonly PlanetGrid _grid;
    private readonly (sbyte X, sbyte Z)[] _values;

    public PlanetCurrent(PlanetAtlas atlas)
    {
        _grid = atlas.Grid;
        _values = new (sbyte, sbyte)[_grid.Count];
        var moving = new Dictionary<int, Vector2>();
        var edge = new List<int>();
        for (int point = 0; point < _grid.Count; point++)
        {
            var flow = atlas.Flow(point);
            if (flow == Vector2.Zero) continue;
            moving[point] = flow;
            edge.Add(point);
        }
        for (int ring = 0; ring < Beyond; ring++)
        {
            var sums = new Dictionary<int, (Vector2 Flow, int Count)>();
            foreach (int point in edge)
                for (int d = 0; d < 8; d++)
                {
                    int next = _grid.Next(point, d);
                    if (moving.ContainsKey(next)) continue;
                    var (flow, count) = sums.GetValueOrDefault(next);
                    sums[next] = (flow + moving[point], count + 1);
                }
            edge.Clear();
            foreach (var (point, sum) in sums)
            {
                moving[point] = sum.Flow / sum.Count;
                edge.Add(point);
            }
        }
        foreach (var (point, flow) in moving) _values[point] = (Small(flow.X), Small(flow.Y));
    }

    private static sbyte Small(float speed) => (sbyte)Math.Clamp(MathF.Round(speed / Fastest * 127), -127, 127);

    /// <summary>Points along one side of the map.</summary>
    public int Size => _grid.Size;

    /// <summary>All points row by row, in parts of <see cref="Fastest"/>.</summary>
    public ReadOnlySpan<(sbyte X, sbyte Z)> Values => _values;

    /// <summary>The current at a place in blocks per second along X and Z.</summary>
    public Vector2 At(float x, float z)
    {
        float column = (x + _grid.Period / 2f) / _grid.Spacing - 0.5f, row = (z + _grid.Period / 2f) / _grid.Spacing - 0.5f;
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        return Vector2.Lerp(Vector2.Lerp(Point(left, top), Point(left + 1, top), column - left),
            Vector2.Lerp(Point(left, top + 1), Point(left + 1, top + 1), column - left), row - top);
    }

    private Vector2 Point(int column, int row)
    {
        var (x, z) = _values[_grid.At(column, row)];
        return new Vector2(x, z) * (Fastest / 127);
    }
}
