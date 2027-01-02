namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// Puts the water of a planet on steps, as there is no one level it all stands at. The ocean is cut at its straits into a
/// few seas, and where that leaves too few, seas are dug far inland. The largest stays the lowest; every other one gets a
/// height of its own, and the land between them slopes or falls off as the distance asks. In the end each higher sea is a large lake with a river down to a lower one.
/// </summary>
internal sealed class SeaSteps
{
    /// <summary>The highest a sea may stand above the ocean. Caves reach up to y 48, and ores should stay near the ground.</summary>
    public const float Highest = 48;
    // All heights are steps of 8, which the coarse levels of detail hit exactly; else the water would have a step where two of them meet.
    private const float Lowest = 16, Between = 8;
    private const int MostSeas = 6, FewestSeas = 5;
    // Seas inland: half their width, the land left around them, how far they lie apart, and the strongest rise of the ground that is no mountain yet.
    private const float NarrowBowl = 420, WideBowl = 760, LandAround = 260, BowlsApart = 2400, Gentle = 0.4f;
    // Smaller ones than this part of the planet stay with their neighbour, or a hollow stays dry.
    private const float LeastSea = 0.006f;
    // In blocks: a strait up to so wide becomes land, and this much of its sides with it.
    private const float WidestStrait = 620, DamHalf = 96, Shore = 44;
    private const float ShallowSea = 1.6f;

    private readonly PlanetGrid _grid;
    // Per point its sea, from 1; 1 is the ocean and 0 land.
    private readonly byte[] _seaOf;
    private readonly float[] _heights;
    // How deep a sea that was dug is; 0 elsewhere.
    private readonly float[] _dug;

    /// <param name="sea">What lies under the one ocean.</param>
    /// <param name="uplift">How fast the ground rises: no sea is dug into mountains.</param>
    public SeaSteps(PlanetGrid grid, int seed, bool[] sea, float[] uplift)
    {
        _grid = grid;
        Sea = (bool[])sea.Clone();
        _dug = new float[grid.Count];
        _seaOf = Split();
        int seas = Dig(_seaOf.Max(), seed, uplift);
        _heights = new float[seas + 1];
        // Each on a step of its own, in any order.
        var steps = Enumerable.Range(0, Math.Max(0, seas - 1)).OrderBy(i => PlanetNoise.Random(i, 5, seed + 870)).ToArray();
        for (int i = 2; i <= seas; i++)
        {
            float between = Between * MathF.Max(1, MathF.Floor((Highest - Lowest) / Between / Math.Max(1, seas - 2)));
            _heights[i] = MathF.Max(Lowest, Highest - steps[i - 2] * between);
        }
        Level = new float[grid.Count];
        Floor = new float[grid.Count];
        grid.ForEach(p => Level[p] = _heights[_seaOf[p]]);
        Lift = Spread();
    }

    /// <summary>All seas, without what became land between them.</summary>
    public bool[] Sea { get; }
    /// <summary>The height of the water at every point of a sea; 0 on land.</summary>
    public float[] Level { get; }
    /// <summary>How much the ground is lifted.</summary>
    public float[] Lift { get; }
    /// <summary>What no river may cut below: the shore keeps the water of a high sea in.</summary>
    public float[] Floor { get; }
    public IReadOnlyList<float> Heights => _heights;
    public int SeaOf(int point) => _seaOf[point];

    /// <summary>The bottom of a sea.</summary>
    public float Bottom(int point, float above) => Level[point] + (_dug[point] < 0 ? _dug[point] : MathF.Min(Landform.SeaDepth(above), _seaOf[point] > 1 ? -ShallowSea : 0));

    private byte[] Split()
    {
        int count = _grid.Count;
        var coast = Away(p => !Sea[p]);
        // From the middles of the seas towards their coasts: where two meet, a strait lies between them.
        int[] order = [.. Enumerable.Range(0, count).Where(p => Sea[p]).OrderByDescending(p => coast[p]).ThenBy(p => p)];
        var leader = new int[count];
        var size = new int[count];
        var dams = new List<int>();
        Array.Fill(leader, -1);
        int Leader(int p)
        {
            while (leader[p] != p) p = leader[p] = leader[leader[p]];
            return p;
        }
        int least = (int)(LeastSea * count);
        foreach (int point in order)
        {
            (leader[point], size[point]) = (point, 1);
            bool dam = false;
            for (int d = 0; d < 8; d++)
            {
                int next = _grid.Next(point, d);
                if (leader[next] < 0) continue;
                int a = Leader(point), b = Leader(next);
                if (a == b) continue;
                if (size[a] < size[b]) (a, b) = (b, a);
                // The points seen so far lie further from the coast than this strait is wide.
                if (size[b] > least && 2 * coast[point] < WidestStrait) dam = true;
                else (leader[b], size[a]) = (a, size[a] + size[b]);
            }
            if (dam) dams.Add(point);
        }
        // Not more seas than steps: the widest straits stay open.
        var groups = order.GroupBy(Leader).Select(g => (g.Key, Size: g.Count())).OrderByDescending(g => g.Size).Take(MostSeas).Select(g => g.Key).ToHashSet();
        bool Parts(int p)
        {
            int first = -1;
            for (int d = 0; d < 8; d++)
            {
                int next = _grid.Next(p, d);
                if (leader[next] < 0 || !groups.Contains(Leader(next))) continue;
                if (first >= 0 && Leader(next) != first) return true;
                first = Leader(next);
            }
            return false;
        }
        var narrow = new bool[count];
        foreach (int p in order) narrow[p] = Parts(p);
        var toDam = Away(p => narrow[p]);
        for (int p = 0; p < count; p++) if (toDam[p] < DamHalf) Sea[p] = false;
        return Number(least);
    }

    private int Dig(int seas, int seed, float[] uplift)
    {
        float[] toMountain = Away(p => uplift[p] > Gentle);
        while (seas < FewestSeas)
        {
            var toSea = Away(p => Sea[p]);
            var toBowl = Away(p => _dug[p] < 0);
            float radius = float.Lerp(NarrowBowl, WideBowl, PlanetNoise.Random(seas, 6, seed + 870));
            // As far from the coasts as it gets, but not always in the very middle.
            int middle = Enumerable.Range(0, _grid.Count).MaxBy(p => MathF.Min(toBowl[p] - BowlsApart, 0) + MathF.Min(toSea[p], 1800) + 2 * MathF.Min(toMountain[p], 1.2f * radius)
                + 500 * PlanetNoise.Fractal(_grid.Column(p) / (float)_grid.Size, _grid.Row(p) / (float)_grid.Size, 9, 2, seed + 871));
            radius = MathF.Min(radius, toSea[middle] - LandAround);
            if (radius < NarrowBowl / 2) break;
            seas++;
            int reach = (int)(1.5f * radius / _grid.Spacing) + 1;
            for (int row = -reach; row <= reach; row++)
            for (int column = -reach; column <= reach; column++)
            {
                int p = _grid.Offset(middle, column, row);
                float edge = radius * (1 + 0.75f * PlanetNoise.Fractal(_grid.Column(p) / (float)_grid.Size, _grid.Row(p) / (float)_grid.Size, 20, 4, seed + 872))
                    - MathF.Sqrt(row * row + column * column) * _grid.Spacing;
                if (edge <= 0 || toSea[p] < LandAround) continue;
                _dug[p] = -ShallowSea - MathF.Min(40, 0.11f * edge);
                (Sea[p], _seaOf[p]) = (true, (byte)seas);
            }
        }
        return seas;
    }

    // What hangs together, the largest first; puddles between the dams fill up.
    private byte[] Number(int least)
    {
        var group = new int[_grid.Count];
        var sizes = new List<int> { 0 };
        var front = new Queue<int>();
        for (int start = 0; start < group.Length; start++)
        {
            if (!Sea[start] || group[start] != 0) continue;
            group[start] = sizes.Count;
            sizes.Add(0);
            front.Enqueue(start);
            while (front.TryDequeue(out int point))
            {
                sizes[^1]++;
                for (int d = 0; d < 8; d++)
                    if (_grid.Next(point, d) is var next && Sea[next] && group[next] == 0)
                    {
                        group[next] = group[start];
                        front.Enqueue(next);
                    }
            }
        }
        var number = new byte[sizes.Count];
        int seas = 0;
        foreach (int i in Enumerable.Range(1, sizes.Count - 1).OrderByDescending(i => sizes[i]).ThenBy(i => i))
            if (seas < MostSeas && (seas == 0 || sizes[i] > least / 2)) number[i] = (byte)++seas;
        var result = new byte[_grid.Count];
        for (int p = 0; p < result.Length; p++)
        {
            result[p] = number[group[p]];
            Sea[p] = result[p] != 0;
        }
        return result;
    }

    // Blocks to the nearest point of a kind.
    private float[] Away(Func<int, bool> isThere)
    {
        var away = new float[_grid.Count];
        for (int p = 0; p < away.Length; p++) away[p] = isThere(p) ? 0 : 1e9f;
        for (int round = 0; round < 2; round++)
        {
            for (int p = 0; p < away.Length; p++) Near(p);
            for (int p = away.Length - 1; p >= 0; p--) Near(p);
        }
        return away;

        void Near(int p)
        {
            if (away[p] == 0) return;
            for (int d = 0; d < 8; d++) away[p] = MathF.Min(away[p], away[_grid.Next(p, d)] + _grid.Step(d));
        }
    }

    // The heights of the seas, and evenly between them over the land: each point the mean of those around it.
    private float[] Spread()
    {
        var known = new bool[_grid.Count];
        var values = new float[_grid.Count];
        // A high sea keeps a strip of shore at its height, the higher one first.
        foreach (int sea in Enumerable.Range(1, _heights.Length - 1).OrderByDescending(i => _heights[i]))
        {
            var away = Away(p => _seaOf[p] == sea);
            for (int p = 0; p < away.Length; p++)
            {
                if (known[p] || away[p] > Shore || Sea[p] && _seaOf[p] != sea) continue;
                (known[p], values[p]) = (true, _heights[sea]);
                if (!Sea[p]) Floor[p] = _heights[sea];
            }
        }
        return Relax(_grid, values, known);
    }

    private static float[] Relax(PlanetGrid grid, float[] values, bool[] known)
    {
        int rounds = 60;
        var result = new float[grid.Count];
        if (grid.Size > 32)
        {
            // Coarse first, or the heights would take thousands of rounds to get far inland.
            var coarse = new PlanetGrid(grid.Size / 2, grid.Period);
            var wide = new float[coarse.Count];
            var fixedThere = new bool[coarse.Count];
            coarse.ForEach(p =>
            {
                int column = 2 * coarse.Column(p), row = 2 * coarse.Row(p), count = 0;
                foreach (int near in new[] { grid.At(column, row), grid.At(column + 1, row), grid.At(column, row + 1), grid.At(column + 1, row + 1) })
                    if (known[near]) (wide[p], count) = (wide[p] + values[near], count + 1);
                if (count > 0) (fixedThere[p], wide[p]) = (true, wide[p] / count);
            });
            wide = Relax(coarse, wide, fixedThere);
            grid.ForEach(p => result[p] = known[p] ? values[p] : coarse.Between(wide, (grid.Column(p) - 0.5f) / 2, (grid.Row(p) - 0.5f) / 2));
        }
        else
        {
            rounds = 2000;
            float mean = Enumerable.Range(0, known.Length).Where(p => known[p]).Select(p => values[p]).DefaultIfEmpty(0).Average();
            grid.ForEach(p => result[p] = known[p] ? values[p] : mean);
        }
        var next = new float[grid.Count];
        for (int round = 0; round < rounds; round++)
        {
            grid.ForEach(p => next[p] = known[p] ? values[p]
                : 0.25f * (result[grid.Next(p, 0)] + result[grid.Next(p, 2)] + result[grid.Next(p, 4)] + result[grid.Next(p, 6)]));
            (result, next) = (next, result);
        }
        return result;
    }

    /// <summary>
    /// Opens every high sea at the lowest pass to a lower one, so that it runs over there and nowhere else. Changes the
    /// ground; <paramref name="drainage"/> must be routed with all seas.
    /// </summary>
    public void Open(Drainage drainage, float[] height)
    {
        // To which sea the water of every point runs.
        var sink = new byte[_grid.Count];
        for (int p = 0; p < sink.Length; p++) sink[p] = _seaOf[p];
        foreach (int p in drainage.Order) sink[p] = sink[drainage.Down[p]];
        for (int sea = 2; sea < _heights.Length; sea++)
        {
            (int From, int To, float Height) pass = (-1, -1, float.PositiveInfinity);
            foreach (int p in drainage.Order)
            {
                if (sink[p] != sea) continue;
                for (int d = 0; d < 8; d++)
                {
                    int next = _grid.Next(p, d);
                    if (sink[next] == sea || _heights[sink[next]] >= _heights[sea]) continue;
                    float top = MathF.Max(drainage.Level[p], drainage.Level[next]);
                    if (top < pass.Height) pass = (p, next, top);
                }
            }
            if (pass.From < 0) continue;
            var way = new List<int>();
            for (int p = pass.From; !Sea[p]; p = drainage.Down[p]) way.Add(p);
            way.Reverse();
            for (int p = pass.To; !Sea[p]; p = drainage.Down[p]) way.Add(p);
            Cut(way, _heights[sea], height);
        }
    }

    /// <summary>
    /// Lowers the large lakes that erosion left to the next step, too, by cutting their outlets deeper. Changes the ground
    /// and tells whether it did; <paramref name="drainage"/> must be routed with the ocean alone.
    /// </summary>
    public bool LowerLakes(Drainage drainage, float[] height)
    {
        const float deep = PlanetAtlas.LakeDepth, enough = 0.6f;
        var seen = new bool[_grid.Count];
        bool any = false;
        var lake = new List<int>();
        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start] || !IsLake(start)) continue;
            lake.Clear();
            lake.Add(start);
            seen[start] = true;
            for (int i = 0; i < lake.Count; i++)
                for (int d = 0; d < 8; d++)
                    if (_grid.Next(lake[i], d) is var next && !seen[next] && IsLake(next))
                    {
                        seen[next] = true;
                        lake.Add(next);
                    }
            if (lake.Count < PlanetAtlas.LeastBroad * _grid.Count) continue;
            float level = lake.Min(p => drainage.Level[p]), step = Between * MathF.Floor(level / Between);
            if (step < Between || level < step + enough) continue;
            // Out of the lake and on, until the water stands no higher than the step; a sea on the same one stays as it is.
            var way = new List<int>();
            for (int p = lake.MinBy(p => drainage.Level[p]); drainage.Down[p] != p && drainage.Level[p] >= step + enough; p = drainage.Down[p]) way.Add(p);
            Cut(way, step, height);
            any = true;
        }
        return any;

        bool IsLake(int p) => drainage.Down[p] != p && drainage.Level[p] - height[p] > deep;
    }

    // Digs a river bed along a way, at whose beginning water then stands at the given height.
    private void Cut(List<int> way, float level, float[] height)
    {
        // It stands a little over its step, and the blocks round down.
        const float over = 0.35f, fall = 0.001f, wallPerBlock = 0.9f;
        float bed = level + over;
        foreach (int p in way)
        {
            height[p] = bed = MathF.Min(height[p], bed - fall);
            // The sides of the cut are steep, but they are slopes.
            const int reach = 6;
            for (int row = -reach; row <= reach; row++)
            for (int column = -reach; column <= reach; column++)
            {
                int near = _grid.Offset(p, column, row);
                float away = MathF.Sqrt(row * row + column * column) * _grid.Spacing;
                if (!Sea[near] && away > 0) height[near] = MathF.Min(height[near], MathF.Max(Floor[near] + PlanetBuilder.LowestLand, bed + 2 + wallPerBlock * away));
            }
        }
    }
}
