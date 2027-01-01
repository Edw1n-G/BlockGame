using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>How a rim around the start is drawn.</summary>
/// <param name="Nearest">Blocks from the start to where it may lie, up to <paramref name="Farthest"/>, and where it lies <paramref name="Best"/>.</param>
/// <param name="Directions">It is kept as its distance in so many directions, a power of two.</param>
/// <param name="Step">Blocks between two distances that are looked at.</param>
/// <param name="AtCities">Whether it runs through cities, which are the gates in it, instead of leaving them all outside.</param>
internal sealed record RimShape(float Nearest, float Farthest, float Best, int Directions, float Step, bool AtCities)
{
    /// <summary>Closes the easy land around the start.</summary>
    public static readonly RimShape Start = new(900, 2300, 1550, 256, 16, AtCities: false);
    /// <summary>Lies between the middle lands and the far, dark ones.</summary>
    public static readonly RimShape Far = new(5400, 7600, 6800, 1024, 32, AtCities: true);

    /// <summary>Whether a line read from a file fits.</summary>
    public bool Allows(float blocks) => blocks >= Nearest && blocks <= Farthest;
}

/// <summary>
/// The closed line of a rim around the start and the gates in it. Chosen once with the planet and kept in its file, because
/// it decides where roads may run. Cannot change, so every thread may read it.
/// </summary>
internal sealed class RimLine
{
    /// <summary>Half the thickness of a rim. Thick enough that digging straight through takes longer than looking for a way.</summary>
    public const float Half = 72;
    /// <summary>Nothing is built, and no road runs, so close to a rim.</summary>
    private const float Apart = 24;
    // A rim ends so far from the middle of a city that is a gate, and is whole again this much further. Towns are smaller.
    private const float CityGate = 165, TownGate = 100, GateEnd = 55;
    /// <summary>A place this near the line is a gate.</summary>
    private const float OnLine = 90;
    private const int MostTries = 10;

    private readonly PlanetGrid _grid;
    private readonly (Vector2 At, float Open)[] _gates;

    public RimLine(PlanetGrid grid, RimShape shape, int start, float[] radii, IEnumerable<PlanetPlace> places)
    {
        (_grid, Shape, Radii, Middle) = (grid, shape, radii, PlanetStrips.Middle(grid, start));
        bool towns = false;
        for (int round = 0; shape.AtCities && round < 2 && _gates is not { Length: > 0 }; round++, towns = true)
            _gates = [.. places.Where(p => p.Kind == (towns ? PlaceKind.Town : PlaceKind.City)).Select(p => PlanetStrips.Middle(grid, p.Point))
                .Where(at => MathF.Abs(Across(at.X, at.Y)) < OnLine).Select(at => (at, towns ? TownGate : CityGate))];
        _gates ??= [];
    }

    public RimShape Shape { get; }
    public float[] Radii { get; }
    public Vector2 Middle { get; }
    /// <summary>The cities that are gates; towns where no city lies on the line.</summary>
    public IEnumerable<Vector2> Gates => _gates.Select(g => g.At);

    /// <summary>
    /// Chooses the line: it keeps away from settlements, leaves cities outside or runs through them, and crosses few rivers
    /// and lakes. Null where the start lies on a small island, which is closed enough, and where no gate would
    /// lead to the far lands.
    /// </summary>
    public static RimLine? Choose(PlanetSurface surface, IReadOnlyList<PlanetPlace> places, int start, RimShape shape)
    {
        if (!shape.AtCities) return Draw(surface, places, start, shape, PlaceKind.City, []);
        // Towns help out where the cities lie badly.
        foreach (var kind in new[] { PlaceKind.City, PlaceKind.Town })
        {
            // A city on a headland leads nowhere. Then the line is drawn anew, past it.
            var useless = new HashSet<int>();
            for (int round = 0; round < MostTries; round++)
            {
                var line = Draw(surface, places, start, shape, kind, useless);
                if (line == null) return null;
                if (line._gates.Length == 0) break;
                var bad = line.LeadingNowhere(surface, start);
                if (bad.Count < line._gates.Length) return line;
                useless.UnionWith(places.Where(p => bad.Contains(p.Point)).Select(p => p.Point));
            }
        }
        // Better open land than one nobody can get to.
        return null;
    }

    // The points of the gates that do not join the land of the start with a large part of the far lands.
    private List<int> LeadingNowhere(PlanetSurface surface, int start)
    {
        const float steepest = 0.9f, large = 0.35f;
        var land = new int[_grid.Count];
        var sizes = new List<int> { 0 };
        for (int p = 0; p < land.Length; p++)
        {
            if (land[p] != 0 || !IsOpen(p)) continue;
            sizes.Add(0);
            var open = new Queue<int>([p]);
            land[p] = sizes.Count - 1;
            while (open.TryDequeue(out int point))
            {
                sizes[^1]++;
                for (int d = 0; d < 8; d += 2)
                {
                    int next = _grid.Next(point, d);
                    if (land[next] != 0 || !IsOpen(next)) continue;
                    land[next] = land[p];
                    open.Enqueue(next);
                }
            }
        }
        int all = Enumerable.Range(0, land.Length).Count(p => land[p] != 0 && Beyond(p));
        // The start itself stands behind the first rim, which has ways for the player.
        int home = land[start];
        var bad = new List<int>();
        foreach (var (at, open) in _gates)
        {
            int gate = _grid.PointAt(at.X, at.Y), reach = (int)((Half + Apart + open) / _grid.Spacing) + 2;
            bool fromHome = false, intoFar = false;
            for (int row = -reach; row <= reach; row++)
            for (int column = -reach; column <= reach; column++)
            {
                int near = _grid.Offset(gate, column, row);
                if (land[near] == 0) continue;
                fromHome |= land[near] == home;
                intoFar |= Beyond(near) && sizes[land[near]] > large * all;
            }
            if (!fromHome || !intoFar) bad.Add(gate);
        }
        return bad;

        // Shut gates and all, so that the two sides are apart.
        bool IsOpen(int p) => !surface.Sea[p] && !surface.IsLake(p) && surface.Slope[p] <= steepest && _grid.Block(p) is var (x, z) && MathF.Abs(Across(x, z)) >= Half + Apart;
        bool Beyond(int p) => _grid.Block(p) is var (x, z) && Across(x, z) > 0;
    }

    private static RimLine? Draw(PlanetSurface surface, IReadOnlyList<PlanetPlace> places, int start, RimShape shape, PlaceKind gate, HashSet<int> useless)
    {
        var grid = surface.Grid;
        int radii = (int)((shape.Farthest - shape.Nearest) / shape.Step) + 1, directions = shape.Directions;
        var cost = new float[directions, radii];
        var near = places.Where(p => p.Point != start && grid.Distance(p.Point, start) < shape.Farthest + 500).Select(p =>
        {
            var at = PlanetStrips.Way(grid, start, p.Point);
            return (p.Kind, IsGate: shape.AtCities && p.Kind == gate && !useless.Contains(p.Point), At: at, Far: at.Length(), Room: p.Kind switch { PlaceKind.City => 420f, PlaceKind.Town => 300, PlaceKind.FloatingIslands => 420, _ => 190 });
        }).ToArray();
        var middle = PlanetStrips.Middle(grid, start);
        int onLand = 0;
        for (int d = 0; d < directions; d++)
        {
            bool anyLand = false;
            var (sin, cos) = MathF.SinCos(d * MathF.Tau / directions);
            for (int i = 0; i < radii; i++)
            {
                float radius = shape.Nearest + i * shape.Step;
                var at = new Vector2(cos, sin) * radius;
                int point = grid.PointAt(middle.X + at.X, middle.Y + at.Y);
                bool sea = surface.Sea[point];
                anyLand |= !sea;
                float here = sea ? 0.4f : surface.IsLake(point) ? 14 : surface.IsRiver(point) ? 5 : 1;
                foreach (var place in near)
                {
                    float away = Vector2.Distance(at, place.At);
                    if (place.IsGate)
                    {
                        // Towards its middle it gets better and better, or the line would have to jump there.
                        if (away < place.Room) here += away < 45 ? -60 : 3;
                    }
                    else if (away < place.Room) here += 60;
                    // Behind a city it would lie inside.
                    else if (!shape.AtCities && place.Kind == PlaceKind.City && radius > place.Far
                             && Vector2.Dot(at, place.At) / radius > MathF.Sqrt(MathF.Max(0, place.Far * place.Far - place.Room * place.Room))) here += 40;
                }
                float off = (radius - shape.Best) / (shape.Farthest - shape.Nearest) * 2;
                cost[d, i] = here + off * off;
            }
            if (anyLand) onLand++;
        }
        if (onLand < directions / 8) return null;

        float[]? best = null;
        float least = float.PositiveInfinity;
        // The line must close, so it is looked for once from every distance it may begin at.
        for (int first = 0; first < radii; first += 2)
        {
            var total = new float[radii];
            Array.Fill(total, float.PositiveInfinity);
            total[first] = 0;
            var from = new sbyte[directions, radii];
            for (int d = 0; d < directions; d++)
            {
                var next = new float[radii];
                for (int i = 0; i < radii; i++)
                {
                    next[i] = float.PositiveInfinity;
                    for (int step = -2; step <= 2; step++)
                    {
                        if (i + step < 0 || i + step >= radii || total[i + step] + 0.25f * step * step is var way && way >= next[i]) continue;
                        (next[i], from[d, i]) = (way, (sbyte)step);
                    }
                    next[i] += cost[d, i];
                }
                total = next;
            }
            if (total[first] >= least) continue;
            least = total[first];
            best = new float[directions];
            for (int d = directions - 1, i = first; d >= 0; i += from[d, i], d--) best[d] = shape.Nearest + i * shape.Step;
        }
        for (int round = 0; round < 3; round++)
        {
            var before = best!;
            best = new float[directions];
            for (int d = 0; d < directions; d++)
                best[d] = MathF.Round(before[d] / 2 + (before[(d + 1) % directions] + before[(d + directions - 1) % directions]) / 4);
        }
        return new RimLine(grid, shape, start, best!, places);
    }

    /// <summary>Blocks from the line to a place, less than 0 on the side of the start; the further away, the less exact.</summary>
    public float Across(float x, float z)
    {
        var at = new Vector2(x, z) - Middle;
        at -= _grid.Period * new Vector2(MathF.Round(at.X / _grid.Period), MathF.Round(at.Y / _grid.Period));
        float far = at.Length();
        if (far < Shape.Nearest - 200 || far > Shape.Farthest + 200) return far < Shape.Nearest ? -Shape.Nearest : Shape.Nearest;
        float radius = Radius(MathF.Atan2(at.Y, at.X), out float change);
        // The line may run aslant.
        return (far - radius) / MathF.Sqrt(1 + change * change / (radius * radius));
    }

    /// <summary>The distance of the line from the start in a direction, and how it changes per radian; smooth between the kept ones.</summary>
    public float Radius(float angle, out float change)
    {
        float at = angle / MathF.Tau * Shape.Directions;
        int before = (int)MathF.Floor(at);
        float t = at - before;
        float a = Of(before - 1), b = Of(before), c = Of(before + 1), d = Of(before + 2);
        // Catmull-Rom.
        float k1 = (c - a) / 2, k2 = a - 2.5f * b + 2 * c - d / 2, k3 = (d - a) / 2 + 1.5f * (b - c);
        change = (k1 + t * (2 * k2 + 3 * t * k3)) * Shape.Directions / MathF.Tau;
        return b + t * (k1 + t * (k2 + t * k3));

        float Of(int direction) => Radii[direction & Shape.Directions - 1];
    }

    /// <summary>How whole the rim is at a place on it: 0 in a gate, 1 away from all.</summary>
    public float Whole(float x, float z)
    {
        float whole = 1;
        foreach (var (at, open) in _gates)
        {
            var away = new Vector2(x, z) - at;
            away -= _grid.Period * new Vector2(MathF.Round(away.X / _grid.Period), MathF.Round(away.Y / _grid.Period));
            whole = MathF.Min(whole, Math.Clamp((away.Length() - open) / GateEnd, 0, 1));
        }
        return whole;
    }

    /// <summary>Whether no road and no house may be at a place.</summary>
    public bool Closes(float x, float z) => MathF.Abs(Across(x, z)) < Half + Apart && Whole(x, z) > 0;
}
