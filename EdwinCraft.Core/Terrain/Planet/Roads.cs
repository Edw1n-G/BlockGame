namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// Roads between cities and towns, and trails that lead over the mountains past an outpost, wherever people live near them.
/// </summary>
/// <param name="closed">Points no road may cross: a rim.</param>
internal sealed class Roads(PlanetSurface surface, bool[] closed)
{
    private const float LongestRoad = 3200, LongestLink = 6000;
    /// <summary>Mountains are ground this high that also stands out above what is around it.</summary>
    private const float MountainHeight = 130, AboveSurroundings = 35;
    private const int MostOutposts = 16;
    private const float OutpostsApart = 1200, NearPeople = 1700;
    /// <summary>What a trail may cost, counted as blocks of flat ground.</summary>
    private const float LongestTrail = 9_000, LongestVillagePath = 4_500;

    private readonly PlanetGrid _grid = surface.Grid;

    /// <summary>
    /// Connects every city and town with its nearest neighbours; roads already there are used again. Groups that have no road
    /// to each other then get one, where they stand on the same land.
    /// </summary>
    public List<PlanetRoad> Connect(IReadOnlyList<PlanetPlace> places, CancellationToken cancel)
    {
        var ends = places.Where(p => p.Kind is PlaceKind.City or PlaceKind.Town).Select(p => p.Point).ToArray();
        var pairs = ends.SelectMany(a => ends.Where(b => b != a).OrderBy(b => _grid.Distance(a, b)).ThenBy(b => b).Take(3)
                .Select(b => (From: Math.Min(a, b), To: Math.Max(a, b)))).Distinct()
            .OrderBy(pair => _grid.Distance(pair.From, pair.To)).ThenBy(pair => pair).ToArray();
        var roads = new List<PlanetRoad>();
        var built = new bool[_grid.Count];
        var search = new Search(_grid.Count);
        var leader = ends.ToDictionary(p => p);
        int Leader(int point) => leader[point] == point ? point : leader[point] = Leader(leader[point]);
        foreach (var (from, to) in pairs)
            if (_grid.Distance(from, to) <= LongestRoad) Build(from, to);
        int[] land = Lands();
        foreach (var (from, to) in ends.SelectMany(a => ends.Where(b => b > a && land[a] == land[b]).Select(b => (From: a, To: b)))
                     .OrderBy(pair => _grid.Distance(pair.From, pair.To)).ThenBy(pair => pair).ToArray())
            if (Leader(from) != Leader(to) && _grid.Distance(from, to) <= LongestLink) Build(from, to);
        return roads;

        void Build(int from, int to)
        {
            cancel.ThrowIfCancellationRequested();
            // No step costs less than 0.35 of its length, so this never misses the best way.
            search.Run(from, _grid.Distance(from, to) * 7, p => p == to, (p, d, next) => RoadCost(p, d, next, built), Next, p => _grid.Distance(p, to) * 0.35f);
            if (search.Found is not { } end) return;
            var way = search.WayTo(end);
            foreach (int point in way) built[point] = true;
            roads.Add(new PlanetRoad(false, way));
            leader[Leader(from)] = Leader(to);
        }
    }

    // Which land each point belongs to, from 1: what one can reach without crossing a sea, a lake or a rim.
    private int[] Lands()
    {
        var land = new int[_grid.Count];
        var front = new Queue<int>();
        for (int start = 0, lands = 0; start < land.Length; start++)
        {
            if (land[start] != 0 || IsClosed(start)) continue;
            land[start] = ++lands;
            front.Enqueue(start);
            while (front.TryDequeue(out int point))
                for (int d = 0; d < 8; d++)
                {
                    int next = _grid.Next(point, d);
                    if (land[next] != 0 || IsClosed(next)) continue;
                    land[next] = land[start];
                    front.Enqueue(next);
                }
        }
        return land;
    }

    /// <summary>A narrow path from every village to the nearest road, town or joined village, if one is near.</summary>
    public List<PlanetRoad> JoinVillages(IReadOnlyList<PlanetPlace> places, IReadOnlyList<PlanetRoad> roads, int? start, CancellationToken cancel)
    {
        // Only what hangs together counts, so that no two villages have a path to each other alone.
        var known = roads.SelectMany(road => road.Points).Concat(places.Where(p => p.Kind != PlaceKind.Village).Select(p => p.Point)).ToHashSet();
        // The start land often has no town; then its villages meet at the one where players start.
        if (start is { } middle) known.Add(middle);
        if (known.Count == 0) return [];
        var goals = new bool[_grid.Count];
        foreach (int point in known) goals[point] = true;
        var paths = new List<PlanetRoad>();
        var search = new Search(_grid.Count);
        // The nearest first: those behind them join their paths.
        foreach (var village in places.Where(p => p.Kind == PlaceKind.Village).OrderBy(v => known.Min(p => _grid.Distance(v.Point, p))).ThenBy(v => v.Point).ToArray())
        {
            cancel.ThrowIfCancellationRequested();
            if (goals[village.Point]) continue;
            search.Run(village.Point, LongestVillagePath, p => goals[p], TrailCost, Next, null);
            if (search.Found is not { } end) continue;
            int[] way = search.WayTo(end);
            foreach (int point in way) goals[point] = true;
            paths.Add(new PlanetRoad(true, way));
        }
        return paths;
    }

    private bool IsClosed(int point) => closed[point] || surface.Sea[point] || surface.IsLake(point);
    private int Next(int point, int direction) => _grid.Next(point, direction);

    private float RoadCost(int point, int direction, int next, bool[] built)
    {
        if (IsClosed(next)) return float.PositiveInfinity;
        float slope = MathF.Abs(surface.Height[next] - surface.Height[point]) / _grid.Step(direction);
        return _grid.Step(direction) * (1 + 3 * slope + 60 * slope * slope) * (built[next] ? 0.35f : 1) + (surface.IsRiver(next) && !built[next] ? 90 : 0);
    }

    private float TrailCost(int point, int direction, int next)
    {
        if (IsClosed(next)) return float.PositiveInfinity;
        float slope = MathF.Abs(surface.Height[next] - surface.Height[point]) / _grid.Step(direction);
        return _grid.Step(direction) * (1 + 2 * slope + 30 * slope * slope) + (surface.IsRiver(next) ? 60 : 0);
    }

    /// <summary>Outposts in the mountains near people, each with a trail down to them, and one down the other side where there is a way.</summary>
    public (List<PlanetPlace> Outposts, List<PlanetRoad> Trails) CrossMountains(IReadOnlyList<PlanetPlace> places, IReadOnlyList<PlanetRoad> roads, CancellationToken cancel)
    {
        var goals = new bool[_grid.Count];
        foreach (int point in roads.SelectMany(road => road.Points)) goals[point] = true;
        foreach (var place in places) goals[place.Point] = true;

        var found = new (int Point, List<int[]> Ways)[MostOutposts];
        var posts = OutpostPlaces(places);
        Parallel.For(0, posts.Count, () => new Search(_grid.Count), (i, _, search) =>
        {
            cancel.ThrowIfCancellationRequested();
            int post = posts[i];
            var ways = new List<int[]>();
            search.Run(post, LongestTrail, p => goals[p], TrailCost, Next, null);
            if (search.Found is { } near)
            {
                ways.Add(search.WayTo(near));
                var (x, z) = _grid.Way(post, near);
                // The other side: more than a right angle away from the first way.
                search.Run(post, LongestTrail, p =>
                {
                    var (toX, toZ) = _grid.Way(post, p);
                    return goals[p] && toX * x + toZ * z < -0.3f * MathF.Sqrt((x * x + z * z) * (float)(toX * toX + toZ * toZ));
                }, TrailCost, Next, null);
                if (search.Found is { } far) ways.Add(search.WayTo(far));
            }
            found[i] = (post, ways);
            return search;
        }, _ => { });

        var reached = found.Take(posts.Count).Where(f => f.Ways.Count > 0).ToList();
        return (reached.Select(f => new PlanetPlace(PlaceKind.Outpost, f.Point)).ToList(),
            reached.SelectMany(f => f.Ways).Select(way => new PlanetRoad(true, way)).ToList());
    }

    private List<int> OutpostPlaces(IReadOnlyList<PlanetPlace> places)
    {
        var worth = new float[_grid.Count];
        int away = Math.Max(1, (int)(380 / _grid.Spacing));
        _grid.ForEach(p =>
        {
            float height = surface.Height[p];
            if (IsClosed(p) || height < MountainHeight) return;
            float around = 0;
            for (int d = 0; d < 8; d++)
                around += MathF.Max(0, surface.Height[_grid.Offset(p, Around[d].X * away, Around[d].Z * away)]) / 8;
            if (height - around < AboveSurroundings) return;
            // High, but on a ledge: nobody builds on a needle.
            worth[p] = MathF.Max(0, MathF.Min(height, PlanetAtlas.CloudHeight + 60) - 220 * surface.Slope[p]);
        });
        var chosen = new List<int>();
        foreach (int point in Enumerable.Range(0, _grid.Count).Where(p => worth[p] > 0).OrderByDescending(p => worth[p]).ThenBy(p => p))
        {
            if (chosen.Any(other => _grid.Distance(other, point) < OutpostsApart)) continue;
            if (!places.Any(place => _grid.Distance(place.Point, point) < NearPeople)) continue;
            chosen.Add(point);
            if (chosen.Count == MostOutposts) break;
        }
        return chosen;
    }

    private static readonly (int X, int Z)[] Around = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)];

    /// <summary>Finds the cheapest way over the grid. Keeps its arrays, so one search can run many times.</summary>
    private sealed class Search(int points)
    {
        private readonly float[] _cost = new float[points];
        private readonly int[] _from = new int[points];
        private readonly PriorityQueue<int, float> _open = new();
        private int _start;

        public int? Found { get; private set; }

        /// <param name="most">Ways that cost more are not looked at.</param>
        /// <param name="rest">What the way from a point to the goal costs at least; null for a search in all directions.</param>
        public void Run(int start, float most, Func<int, bool> isGoal, Func<int, int, int, float> cost, Func<int, int, int> next, Func<int, float>? rest)
        {
            Array.Fill(_cost, float.PositiveInfinity);
            _open.Clear();
            (_start, Found, _cost[start]) = (start, null, 0);
            _open.Enqueue(start, 0);
            while (_open.TryDequeue(out int point, out float priority))
            {
                if (point != start && isGoal(point))
                {
                    Found = point;
                    return;
                }
                if (priority > _cost[point] + (rest?.Invoke(point) ?? 0) + 0.01f) continue; // A better way was found since.
                for (int d = 0; d < 8; d++)
                {
                    int to = next(point, d);
                    float total = _cost[point] + cost(point, d, to);
                    if (total >= _cost[to] || total >= most) continue;
                    (_cost[to], _from[to]) = (total, point);
                    _open.Enqueue(to, total + (rest?.Invoke(to) ?? 0));
                }
            }
        }

        public int[] WayTo(int end)
        {
            var way = new List<int> { end };
            while (end != _start) way.Add(end = _from[end]);
            way.Reverse();
            return [.. way];
        }
    }
}
