using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// The roads and trails of a planet as a net one can travel: which points are joined, the shortest way between two of
/// them, and where that way runs in blocks, bent as the road one sees (<see cref="PlanetPaths"/>). Thread safe.
/// </summary>
public sealed class RoadNet
{
    private readonly PlanetAtlas _atlas;
    private readonly Dictionary<int, HashSet<int>> _next = [];

    public RoadNet(PlanetAtlas atlas)
    {
        _atlas = atlas;
        foreach (var road in atlas.Roads)
            for (int i = 1; i < road.Points.Length; i++)
            {
                Of(road.Points[i - 1]).Add(road.Points[i]);
                Of(road.Points[i]).Add(road.Points[i - 1]);
            }

        HashSet<int> Of(int point) => _next.TryGetValue(point, out var set) ? set : _next[point] = [];
    }

    /// <summary>The points reached from <paramref name="start"/> along roads, nearest first, with the blocks to them and the point before each (itself for the start).</summary>
    public IEnumerable<(int Point, float Way, int Before)> From(int start, float longest)
    {
        var ways = new Dictionary<int, (float Way, int Before)> { [start] = (0, start) };
        var open = new PriorityQueue<int, (float, int)>();
        open.Enqueue(start, (0, start));
        while (open.TryDequeue(out int point, out var at))
        {
            if (at.Item1 > ways[point].Way) continue;
            yield return (point, at.Item1, ways[point].Before);
            if (!_next.TryGetValue(point, out var beside)) continue;
            foreach (int to in beside)
            {
                float way = at.Item1 + _atlas.Grid.Distance(point, to);
                if (way > longest || ways.TryGetValue(to, out var known) && known.Way <= way) continue;
                ways[to] = (way, point);
                open.Enqueue(to, (way, to));
            }
        }
    }

    /// <summary>
    /// The middle of the road from one point to another in blocks; null when none of at most <paramref name="longest"/>
    /// blocks leads there. It does not jump at the edge of the map, so it may leave the map there.
    /// </summary>
    public IReadOnlyList<Vector2>? Line(int from, int to, float longest)
    {
        var before = new Dictionary<int, int>();
        foreach (var (point, _, last) in From(from, longest))
        {
            before[point] = last;
            if (point == to) break;
        }
        if (!before.ContainsKey(to)) return null;
        var points = new List<int> { to };
        while (points[^1] != from) points.Add(before[points[^1]]);
        points.Reverse();
        return Bent(points);
    }

    private List<Vector2> Bent(List<int> points)
    {
        var grid = _atlas.Grid;
        var line = new List<Vector2>();
        for (int i = 0; i < points.Count; i++)
        {
            int point = points[i];
            Vector2 Half(int to) => PlanetStrips.Way(grid, point, to) / 2;
            Vector2? back = i > 0 ? Half(points[i - 1]) : null, on = i + 1 < points.Count ? Half(points[i + 1]) : null;
            // Where roads meet, and at their ends, they run straight to the point; elsewhere they pass it in a bend.
            if (back is { } a && on is { } c && _next[point].Count == 2) Add(point, a, Vector2.Zero, c);
            else
            {
                if (back is { } come) Add(point, come, come / 2, Vector2.Zero);
                if (on is { } go) Add(point, Vector2.Zero, go / 2, go);
            }
        }
        return line;

        void Add(int point, Vector2 a, Vector2 b, Vector2 c)
        {
            foreach (var piece in PlanetStrips.Bend(grid, _atlas.Seed, point, a, b, c, 0, 0, 0, 0))
            {
                if (line.Count == 0) line.Add(piece.From);
                var step = piece.To - line[^1];
                line.Add(line[^1] + step - grid.Period * new Vector2(MathF.Round(step.X / grid.Period), MathF.Round(step.Y / grid.Period)));
            }
        }
    }
}
