using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet.Deep;

/// <summary>
/// The rivers of the deep world: each begins in a pool below falling water and runs downhill to one of the lowest lakes, as the
/// ground leads it. Places count from the middle of the hollow. Cannot change, so every thread may read it.
/// </summary>
internal sealed class DeepRivers
{
    // Blocks between two places that are looked at for the way of a river.
    private const int Cell = 32;
    private const int Reach = (int)(DeepMap.Widest / Cell) + 1, Side = 2 * Reach + 1;
    private const int MostFalls = 24, Tries = 1500;
    private const float Apart = 470, FromWall = 330, FromStairs = 260;
    // A river shapes the ground so far beside it.
    private const float Bank = 46;
    private const int Bucket = 64;

    private readonly record struct Part(Vector2 From, Vector2 To, float High, float Low, float Half);
    public readonly record struct Fall(Vector2 At, int Level, float Pool, float Radius);

    private readonly Dictionary<(int, int), List<Part>> _parts = [];
    private readonly Dictionary<(int, int), List<Fall>> _pools = [];
    private readonly DeepMap _map;

    public IReadOnlyList<Fall> Falls { get; }

    public DeepRivers(DeepMap map, int seed)
    {
        _map = map;
        var height = new float[Side * Side];
        var closed = new bool[Side * Side];
        var stairs = map.Sea - map.Middle;
        Parallel.For(0, Side, row =>
        {
            for (int column = 0; column < Side; column++)
            {
                int cell = row * Side + column;
                var at = Place(cell);
                var (edge, floor, ceiling) = map.Natural(at);
                height[cell] = floor;
                closed[cell] = edge < 110 || ceiling - floor < 30 || Vector2.Distance(at, stairs) < 130;
            }
        });

        // From the lakes up: every place learns where its water runs, also out of hollows.
        var down = new int[Side * Side];
        Array.Fill(down, -1);
        // Places on the way to the lake.
        var steps = new int[Side * Side];
        var open = new PriorityQueue<int, (float, int)>();
        for (int cell = 0; cell < down.Length; cell++)
        {
            if (closed[cell] || height[cell] > DeepMap.Lakes - 2) continue;
            down[cell] = cell;
            open.Enqueue(cell, (DeepMap.Lakes, cell));
        }
        while (open.TryDequeue(out int cell, out var at))
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                // Nothing outside is open, so no neighbour lies beyond the grid.
                int next = cell + dz * Side + dx;
                if (next < 0 || next >= down.Length || closed[next] || down[next] >= 0) continue;
                (down[next], steps[next]) = (cell, steps[cell] + 1);
                open.Enqueue(next, (MathF.Max(at.Item1, height[next]), next));
            }

        var falls = new List<Fall>();
        var levels = new Dictionary<int, float>();
        // The longest rivers first.
        foreach (var (i, source) in Enumerable.Range(0, Tries).Select(i => (Try: i, Source: Source(i))).OrderByDescending(s => steps[s.Source] * (0.5f + 0.5f * Random(s.Try, 6))).ThenBy(s => s.Try))
        {
            if (falls.Count == MostFalls) break;
            var at = Place(source);
            if (closed[source] || down[source] < 0 || down[source] == source || height[source] is > -625 or < DeepMap.Lakes + 9) continue;
            if (map.EdgeAt(at) < FromWall || Vector2.Distance(at, stairs) < FromStairs || falls.Any(f => Vector2.Distance(f.At, at) < Apart)) continue;
            float radius = 3.5f + 3 * Random(i, 3);
            var fall = new Fall(at, (int)MathF.Floor(height[source]), radius + 9 + 8 * Random(i, 4), radius);
            falls.Add(fall);
            Keep(_pools, fall.At, fall.At, fall.Pool, fall);
            Run(source, fall.Level, 2.8f + 2.8f * Random(i, 5));
        }
        Falls = falls;

        int Source(int i)
        {
            float angle = Random(i, 1) * MathF.Tau, away = DeepMap.Radius * MathF.Sqrt(Random(i, 2));
            return CellAt(away * new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
        }

        float Random(int a, int b) => PlanetNoise.Random(a, b, seed + 900);

        void Run(int source, float level, float half)
        {
            var way = new List<(Vector2 At, float Level)>();
            float least = DeepMap.Lakes;
            for (int cell = source; ; cell = down[cell])
            {
                // Into another river, or a lake.
                bool joins = cell != source && levels.ContainsKey(cell), ends = down[cell] == cell;
                if (joins) least = levels[cell];
                level = joins ? MathF.Min(level, levels[cell]) : ends ? DeepMap.Lakes : MathF.Min(level, height[cell]);
                // Not in straight lines from place to place.
                var off = cell == source ? Vector2.Zero : 22 * new Vector2(Random(cell, 11) - 0.5f, Random(cell, 12) - 0.5f);
                way.Add((Place(cell) + off, level));
                if (joins || ends) break;
                levels[cell] = level;
            }
            for (int i = 0; i < way.Count; i++) way[i] = (way[i].At, MathF.Max(way[i].Level, least));
            for (int round = 0; round < 2; round++) way = Rounded(way);
            for (int i = 1; i < way.Count; i++)
                Keep(_parts, way[i - 1].At, way[i].At, half + Bank, new Part(way[i - 1].At, way[i].At, way[i - 1].Level, way[i].Level, half));
        }
    }

    // Cuts the corners; both ends stay.
    private static List<(Vector2 At, float Level)> Rounded(List<(Vector2 At, float Level)> way)
    {
        var result = new List<(Vector2, float)> { way[0] };
        for (int i = 1; i < way.Count; i++)
        {
            var (a, b) = (way[i - 1], way[i]);
            if (i > 1) result.Add((Vector2.Lerp(a.At, b.At, 0.25f), float.Lerp(a.Level, b.Level, 0.25f)));
            if (i < way.Count - 1) result.Add((Vector2.Lerp(a.At, b.At, 0.75f), float.Lerp(a.Level, b.Level, 0.75f)));
        }
        result.Add(way[^1]);
        return result;
    }

    private static Vector2 Place(int cell) => Cell * new Vector2(cell % Side - Reach, cell / Side - Reach);
    private static int CellAt(Vector2 at) => ((int)MathF.Round(at.Y / Cell) + Reach) * Side + (int)MathF.Round(at.X / Cell) + Reach;

    private static (int, int) BucketOf(Vector2 at) => ((int)MathF.Floor(at.X / Bucket), (int)MathF.Floor(at.Y / Bucket));

    private static void Keep<T>(Dictionary<(int, int), List<T>> buckets, Vector2 from, Vector2 to, float around, T value)
    {
        var (x0, z0) = BucketOf(Vector2.Min(from, to) - new Vector2(around));
        var (x1, z1) = BucketOf(Vector2.Max(from, to) + new Vector2(around));
        for (int x = x0; x <= x1; x++)
        for (int z = z0; z <= z1; z++)
        {
            if (!buckets.TryGetValue((x, z), out var list)) buckets[(x, z)] = list = [];
            list.Add(value);
        }
    }

    /// <summary>Digs bed and banks into the ground of a column and tells up to where water stands.</summary>
    public int Shape(Vector2 at, ref float floor, out bool falls)
    {
        falls = false;
        var bucket = BucketOf(at);
        float nearest = float.MaxValue, level = 0, half = 1;
        if (_parts.TryGetValue(bucket, out var parts))
            foreach (var part in parts)
            {
                var way = part.To - part.From;
                float along = way == Vector2.Zero ? 0 : Math.Clamp(Vector2.Dot(at - part.From, way) / way.LengthSquared(), 0, 1);
                float beside = Vector2.Distance(at, part.From + along * way) - part.Half;
                if (beside < nearest) (nearest, level, half) = (beside, float.Lerp(part.High, part.Low, along), part.Half);
            }
        if (_pools.TryGetValue(bucket, out var pools))
            foreach (var pool in pools)
            {
                float away = Vector2.Distance(at, pool.At), beside = away - pool.Pool - 3 * _map.Noise(at, 24, 1, 31);
                if (beside < 0 || beside < nearest) (nearest, level, half) = (beside, pool.Level, pool.Pool);
                falls |= away < pool.Radius + 2 && _map.IsIn(at - pool.At, pool.Radius);
            }
        // In a lake a river is over.
        if (nearest > Bank || level <= DeepMap.Lakes + 1 && floor < DeepMap.Lakes) return PlanetWater.None;
        int surface = (int)MathF.Floor(level);
        if (nearest < 0)
        {
            float middle = Math.Clamp(-nearest / half, 0, 1);
            floor = surface - 1 - MathF.Min(half, 4) * middle;
            return surface;
        }
        // Banks hold the water in where the ground lies lower, and are no walls where it lies higher.
        floor = Math.Clamp(floor, level + 1.3f - 0.8f * MathF.Max(0, nearest - 3), level + 1.8f + 1.3f * MathF.Max(0, nearest - 2));
        return PlanetWater.None;
    }
}
