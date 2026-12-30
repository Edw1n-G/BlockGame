namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// Where the sea is and where the ground rises: noise for the coasts, one large basin that keeps the ocean together, and
/// plates that push up mountains where they meet.
/// </summary>
internal sealed class Landform
{
    /// <summary>The part of the planet under the sea: enough for an ocean, the rest is for playing.</summary>
    public const float SeaShare = 0.25f;
    /// <summary>The deepest sea floor.</summary>
    public const float SeaFloor = -140;

    // The basin: how strongly it pulls the ground down at least, and its size as a part of the planet.
    private const float BasinStrength = 0.45f, BasinWidth = 0.17f, BasinHeight = 0.13f;
    // On some planets a sea beside it joins the ocean just before it is large enough; then the basin is made
    // stronger and wider, step by step.
    private const float StrengthStep = 0.05f, WidthStep = 0.05f, SeaTolerance = 0.02f;
    // The same must hold with the water a little higher and lower, or a finer grid could close the strait to half of the ocean.
    private const float Tide = 0.008f;
    private const int StrengthSteps = 20;
    /// <summary>Points along one side of the grid the ocean is chosen on, fine enough for every strait the noise makes.</summary>
    private const int OceanSize = 512;
    private const int Plates = 11;
    /// <summary>Half the width of the mountains along a border between plates, as a part of the planet.</summary>
    private const float RangeWidth = 0.03f;

    private readonly int _seed;
    private readonly (float U, float V, float MoveU, float MoveV)[] _plates;
    private readonly float _basinU, _basinV;
    // What the ocean is on the grid it is chosen on, with one point more on each side.
    private readonly PlanetGrid _oceanGrid;
    private readonly bool[] _ocean;
    private readonly int _step;
    private readonly float _coast;

    public Landform(int seed)
    {
        _seed = seed;
        _plates = new (float, float, float, float)[Plates];
        for (int i = 0; i < Plates; i++)
        {
            var (sin, cos) = MathF.SinCos(PlanetNoise.Random(i, 3, seed + 7) * MathF.Tau);
            _plates[i] = (PlanetNoise.Random(i, 1, seed + 7), PlanetNoise.Random(i, 2, seed + 7), cos, sin);
        }
        // Halfway between the equator and the cold belt, on either side, so that the ocean has no ice over its middle.
        _basinU = PlanetNoise.Random(1, 1, seed + 50);
        _basinV = 0.5f + (PlanetNoise.Random(1, 2, seed + 50) < 0.5f ? -0.24f : 0.24f);
        _oceanGrid = new PlanetGrid(OceanSize, OceanSize);
        (_ocean, _step, _coast) = ChooseOcean();
    }

    /// <summary>
    /// Height above the coast in an own measure, for every point: below 0 is sea. There is one ocean. Other hollows below
    /// its level are turned over and become uplands, so that nobody finds a sea without a way out.
    /// </summary>
    public float[] AboveCoast(PlanetGrid grid)
    {
        var above = new float[grid.Count];
        grid.ForEach(p =>
        {
            float u = grid.Column(p) / (float)grid.Size, v = grid.Row(p) / (float)grid.Size;
            above[p] = Sunk(Raw(u, v), _step) - _coast;
            if (above[p] < 0 && !_ocean[_oceanGrid.At((int)MathF.Round(u * OceanSize), (int)MathF.Round(v * OceanSize))]) above[p] = -above[p];
        });
        // A finer grid can cut a bay off. A coarser one cannot see all straits, and is only on the way to a finer one.
        if (grid.Size < OceanSize) return above;
        var ocean = LargestBelow(grid, above, 0);
        for (int p = 0; p < above.Length; p++) if (above[p] < 0 && !ocean[p]) above[p] = -above[p];
        return above;
    }

    // The largest group of points that lie below a height and touch each other, if only at a corner: a strait may be narrow.
    private static bool[] LargestBelow(PlanetGrid grid, float[] values, float height)
    {
        var group = new int[grid.Count];
        var front = new Queue<int>();
        int groups = 0, largest = 0, most = 0;
        for (int start = 0; start < group.Length; start++)
        {
            if (group[start] != 0 || !(values[start] < height)) continue;
            int size = 0;
            group[start] = ++groups;
            front.Enqueue(start);
            while (front.TryDequeue(out int point))
            {
                size++;
                for (int d = 0; d < 8; d++)
                {
                    int next = grid.Next(point, d);
                    if (group[next] != 0 || !(values[next] < height)) continue;
                    group[next] = groups;
                    front.Enqueue(next);
                }
            }
            if (size > most) (most, largest) = (size, groups);
        }
        return Array.ConvertAll(group, g => g != 0 && g == largest);
    }

    /// <summary>Raises the water until one sea alone covers its share, with a stronger basin where that does not work out.</summary>
    private (bool[] Ocean, int Step, float Coast) ChooseOcean()
    {
        var grid = _oceanGrid;
        var raw = new (float Ground, float Away)[grid.Count];
        grid.ForEach(p => raw[p] = Raw(grid.Column(p) / (float)grid.Size, grid.Row(p) / (float)grid.Size));
        var values = new float[grid.Count];
        (float Off, int Step, float Coast) best = (float.MaxValue, 0, 0);
        for (int step = 0; step <= StrengthSteps && best.Off > SeaTolerance; step++)
        {
            int now = step;
            grid.ForEach(p => values[p] = Sunk(raw[p], now));
            foreach (float coast in Coasts(grid, values))
            {
                float off = 0;
                foreach (float height in new[] { coast - Tide, coast, coast + Tide })
                    off = MathF.Max(off, MathF.Abs(LargestBelow(grid, values, height).Count(sea => sea) / (float)grid.Count - SeaShare));
                if (off < best.Off) best = (off, step, coast);
            }
        }
        grid.ForEach(p => values[p] = Sunk(raw[p], best.Step));
        var ocean = LargestBelow(grid, values, best.Coast);
        var wider = new bool[ocean.Length];
        grid.ForEach(p =>
        {
            wider[p] = ocean[p];
            for (int d = 0; d < 8; d++) wider[p] |= ocean[grid.Next(p, d)];
        });
        return (wider, best.Step, best.Coast);
    }

    // The heights of the water just before and just after the largest sea reaches its share.
    private static float[] Coasts(PlanetGrid grid, float[] values)
    {
        var order = new int[grid.Count];
        for (int p = 0; p < order.Length; p++) order[p] = p;
        Array.Sort((float[])values.Clone(), order);
        // Which points hang together, while they go under one after the other.
        var leader = new int[grid.Count];
        var size = new int[grid.Count];
        Array.Fill(leader, -1);
        int Leader(int point)
        {
            while (leader[point] != point) point = leader[point] = leader[leader[point]];
            return point;
        }
        int most = 0;
        for (int i = 0; i < order.Length - 1; i++)
        {
            int point = order[i];
            (leader[point], size[point]) = (point, 1);
            for (int d = 0; d < 8; d++)
            {
                int next = grid.Next(point, d);
                if (leader[next] < 0) continue;
                int a = Leader(point), b = Leader(next);
                if (a == b) continue;
                if (size[a] < size[b]) (a, b) = (b, a);
                (leader[b], size[a]) = (a, size[a] + size[b]);
            }
            most = Math.Max(most, size[Leader(point)]);
            if (most >= SeaShare * grid.Count) return [values[point], values[order[i + 1]]];
        }
        return [];
    }

    // The ground with the basin pulling at it, which every step makes stronger and wider.
    private static float Sunk((float Ground, float Away) raw, int step)
    {
        float wider = 1 + step * WidthStep;
        return raw.Ground - (BasinStrength + step * StrengthStep) * MathF.Exp(-raw.Away / (wider * wider));
    }

    // The ground without the basin, and how far from the middle of the basin it lies: the square of the way, 1 at its width.
    private (float Ground, float Away) Raw(float u, float v)
    {
        // Bending the place where the noise is read makes bays and headlands instead of round blobs.
        float bentU = u + 0.055f * PlanetNoise.Fractal(u, v, 4, 3, _seed + 100), bentV = v + 0.055f * PlanetNoise.Fractal(u, v, 4, 3, _seed + 200);
        float fromU = Short(bentU - _basinU), fromV = Short(bentV - _basinV);
        float away = fromU * fromU / (BasinWidth * BasinWidth) + fromV * fromV / (BasinHeight * BasinHeight);
        return (PlanetNoise.Fractal(bentU, bentV, 3, 6, _seed + 1, 0.52f), away);
    }

    public static float SeaDepth(float above) => Math.Clamp(above * 420, SeaFloor, -PlanetBuilder.LowestLand);

    /// <summary>How fast each point of the land rises, and how far it is from the next border between plates (as a part of the planet).</summary>
    public (float[] Uplift, float[] Border) Rise(PlanetGrid grid, float[] aboveCoast)
    {
        var uplift = new float[grid.Count];
        var border = new float[grid.Count];
        grid.ForEach(p =>
        {
            float u = grid.Column(p) / (float)grid.Size, v = grid.Row(p) / (float)grid.Size;
            var (distance, push) = PlateBorder(u, v);
            float inland = Math.Clamp(aboveCoast[p] / 0.1f, 0, 1);
            float hills = 0.1f + 0.2f * MathF.Max(0, PlanetNoise.Fractal(u, v, 7, 3, _seed + 300) + 0.15f);
            float range = MathF.Exp(-distance * distance / (RangeWidth * RangeWidth)) * MathF.Max(0, push);
            uplift[p] = inland * (hills + 1.5f * range) + 0.01f;
            border[p] = distance;
        });
        return (uplift, border);
    }

    // The distance to the nearest border and how hard the two plates push against each other there.
    private (float Distance, float Push) PlateBorder(float u, float v)
    {
        float bentU = u + 0.05f * PlanetNoise.Fractal(u, v, 5, 4, _seed + 400), bentV = v + 0.05f * PlanetNoise.Fractal(u, v, 5, 4, _seed + 500);
        (float Square, int Plate, float U, float V) first = (float.MaxValue, 0, 0, 0), second = first;
        for (int i = 0; i < Plates; i++)
        {
            float du = Short(_plates[i].U - bentU), dv = Short(_plates[i].V - bentV);
            var here = (du * du + dv * dv, i, du, dv);
            if (here.Item1 < first.Square) (first, second) = (here, first);
            else if (here.Item1 < second.Square) second = here;
        }
        float normalU = second.U - first.U, normalV = second.V - first.V, apart = MathF.Sqrt(normalU * normalU + normalV * normalV) + 1e-6f;
        var (a, b) = (_plates[first.Plate], _plates[second.Plate]);
        float closing = ((a.MoveU - b.MoveU) * normalU + (a.MoveV - b.MoveV) * normalV) / apart;
        return ((second.Square - first.Square) / (2 * apart), closing * 0.6f + 0.25f);
    }

    private static float Short(float way) => way - MathF.Round(way);

    /// <summary>Small bumps where erosion has made the ground too even; none on the shore.</summary>
    public float Bumps(PlanetGrid grid, int point, float height) =>
        MathF.Min(1, height / 14) * 17 * PlanetNoise.Fractal(grid.Column(point) / (float)grid.Size, grid.Row(point) / (float)grid.Size, 24, 3, _seed + 600);
}
