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
    // So far behind the middle of a city the line runs, which leaves the city whole. Towns are smaller.
    private const float BehindCity = 165 + Half + 18, BehindTown = 100 + Half + 18;
    /// <summary>The line passes this near the place behind a city where the gate is to be, or there is none.</summary>
    private const float OnLine = 70;
    // Half the width of the canyon that is the gate, and what of it roads keep away from its sides.
    private const float Canyon = 22, Sides = 9;
    /// <summary>A canyon is so much longer than the rim is thick, to both sides.</summary>
    private const float CanyonEnd = 40;
    /// <summary>The ground of the two sides meets so near to the line, deep inside the rock.</summary>
    public const float StepHalf = 20;
    // Through a gate the ground goes down evenly, from the inner end of the rim to so many blocks beyond the outer one, and there falls off to the sides over as many blocks.
    private const float RampBeyond = 150, RampSide = 110;
    private const int MostTries = 6;
    /// <summary>With fewer cities as gates, towns are gates as well.</summary>
    private const int LeastGates = 3;

    private readonly PlanetGrid _grid;
    // Where the canyons cross the line, and the way through them.
    private readonly (Vector2 At, Vector2 Outwards, int City)[] _gates;
    private readonly float _canyon;

    public RimLine(PlanetGrid grid, RimShape shape, int start, float[] radii, IEnumerable<PlanetPlace> places)
    {
        (_grid, Shape, Radii, Middle) = (grid, shape, radii, PlanetStrips.Middle(grid, start));
        // A road must fit through between the points of a coarse map, too.
        _canyon = MathF.Max(Canyon, 0.75f * grid.Spacing + Sides);
        _gates = [];
        if (!shape.AtCities) return;
        _gates = [.. places.Where(p => p.Kind == PlaceKind.City).SelectMany(Gate)];
        if (_gates.Length < LeastGates) _gates = [.. _gates, .. places.Where(p => p.Kind == PlaceKind.Town).SelectMany(Gate)];

        IEnumerable<(Vector2, Vector2, int)> Gate(PlanetPlace place)
        {
            var at = PlanetStrips.Way(grid, start, place.Point);
            float far = at.Length();
            if (far <= 1) yield break;
            float radius = Radius(MathF.Atan2(at.Y, at.X), out _);
            if (MathF.Abs(radius - far - Behind(place.Kind)) < OnLine) yield return (Middle + at / far * radius, at / far, place.Point);
        }
    }

    private static float Behind(PlaceKind kind) => kind == PlaceKind.City ? BehindCity : BehindTown;

    public RimShape Shape { get; }
    public float[] Radii { get; }
    public Vector2 Middle { get; }
    /// <summary>The canyons through the rim, each with the point of the city in front of it; of a town where few cities lie well.</summary>
    public IEnumerable<(Vector2 At, int City)> Gates => _gates.Select(g => (g.At, g.City));

    /// <summary>
    /// Chooses the line: it keeps away from settlements, leaves cities outside or runs through them, and crosses few rivers
    /// and lakes. Null where the start lies on a small island, which is closed enough, and where no gate would
    /// lead to the far lands.
    /// </summary>
    public static RimLine? Choose(PlanetSurface surface, IReadOnlyList<PlanetPlace> places, int start, RimShape shape)
    {
        if (!shape.AtCities) return Draw(surface, places, start, shape, false, []);
        RimLine? best = null;
        int most = 0;
        // Towns help out where too few cities lie well.
        foreach (bool towns in new[] { false, true })
        {
            // A gate may lead nowhere, as on an island. Then the line is drawn anew, past it.
            var useless = new HashSet<int>();
            for (int round = 0; round < MostTries; round++)
            {
                var line = Draw(surface, places, start, shape, towns, useless);
                if (line == null) return null;
                var bad = line.LeadingNowhere(surface, start);
                int good = line._gates.Length - bad.Count;
                if (good > most) (best, most) = (line, good);
                if (most >= LeastGates) return best;
                if (bad.Count == 0) break;
                useless.UnionWith(bad);
            }
        }
        // Better open land than one nobody can get to.
        return best;
    }

    // The cities whose gates do not join the land of the start with a large part of the far lands.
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
        foreach (var (at, _, city) in _gates)
        {
            int gate = _grid.PointAt(at.X, at.Y), reach = (int)((Half + Apart) / _grid.Spacing) + 3;
            bool fromHome = false, intoFar = false;
            for (int row = -reach; row <= reach; row++)
            for (int column = -reach; column <= reach; column++)
            {
                int near = _grid.Offset(gate, column, row);
                if (land[near] == 0) continue;
                fromHome |= land[near] == home;
                intoFar |= Beyond(near) && sizes[land[near]] > large * all;
            }
            if (!fromHome || !intoFar) bad.Add(city);
        }
        return bad;

        // Shut gates and all, so that the two sides are apart.
        bool IsOpen(int p) => !surface.Sea[p] && !surface.IsLake(p) && surface.Slope[p] <= steepest && _grid.Block(p) is var (x, z) && MathF.Abs(Across(x, z)) >= Half + Apart;
        bool Beyond(int p) => _grid.Block(p) is var (x, z) && Across(x, z) > 0;
    }

    private static RimLine? Draw(PlanetSurface surface, IReadOnlyList<PlanetPlace> places, int start, RimShape shape, bool towns, HashSet<int> useless)
    {
        var grid = surface.Grid;
        int radii = (int)((shape.Farthest - shape.Nearest) / shape.Step) + 1, directions = shape.Directions;
        var cost = new float[directions, radii];
        var near = places.Where(p => p.Point != start && grid.Distance(p.Point, start) < shape.Farthest + 500).Select(p =>
        {
            var at = PlanetStrips.Way(grid, start, p.Point);
            return (p.Kind, IsGate: shape.AtCities && (p.Kind == PlaceKind.City || towns && p.Kind == PlaceKind.Town) && !useless.Contains(p.Point), At: at, Far: at.Length(), Room: p.Kind switch { PlaceKind.City => 420f, PlaceKind.Town => 300, PlaceKind.FloatingIslands => 420, _ => 190 });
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
                // It closes over water as well, but rather stands on land.
                float here = sea || surface.IsLake(point) ? 4 : surface.IsRiver(point) ? 5 : 1;
                foreach (var place in near)
                {
                    float away = Vector2.Distance(at, place.At);
                    if (place.IsGate)
                    {
                        float toGate = Vector2.Distance(at, place.At * (1 + Behind(place.Kind) / place.Far));
                        // Only right there, or the line would run around the city to stay near it.
                        if (toGate < 45) here -= place.Kind == PlaceKind.City ? 60 : 40;
                        else if (away < Behind(place.Kind)) here += 60;
                        else if (away < place.Room) here += 3;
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

    /// <summary>Blocks from the nearest side of a canyon through the rim into the rock; less than 0 in the canyon, much away from all.</summary>
    public float FromGate(float x, float z)
    {
        float from = float.MaxValue;
        foreach (var (at, outwards, _) in _gates)
        {
            var away = new Vector2(x, z) - at;
            away -= _grid.Period * new Vector2(MathF.Round(away.X / _grid.Period), MathF.Round(away.Y / _grid.Period));
            float along = MathF.Abs(Vector2.Dot(away, outwards));
            if (along > Half + Apart + CanyonEnd) continue;
            from = MathF.Min(from, MathF.Abs(away.X * outwards.Y - away.Y * outwards.X) - _canyon);
        }
        return from;
    }

    /// <summary>
    /// The ground of a gate, 1 on the side of the middle lands and 0 on the far one: null away from all gates. Inside tells how much it
    /// decides alone, 1 in the canyon and 0 in the rock; beyond the rim it only fills up what is lower.
    /// </summary>
    /// <param name="wider">Look so many blocks further around.</param>
    public (float Level, float Inside)? Ramp(float x, float z, float wider)
    {
        foreach (var (at, outwards, _) in _gates)
        {
            var away = new Vector2(x, z) - at;
            away -= _grid.Period * new Vector2(MathF.Round(away.X / _grid.Period), MathF.Round(away.Y / _grid.Period));
            float along = Vector2.Dot(away, outwards), aside = MathF.Abs(away.X * outwards.Y - away.Y * outwards.X) - _canyon;
            if (along < -Half - Apart - CanyonEnd - wider || along > Half + RampBeyond + wider || aside > RampSide + wider) continue;
            float level = Math.Clamp((Half + RampBeyond - along) / (2 * Half + RampBeyond), 0, 1);
            float inside = Math.Clamp(1 - aside / 20, 0, 1);
            // No canyon any more: a heap of earth at its mouth.
            float beyond = Math.Clamp((along - Half) / 20, 0, 1);
            return (MathF.Max(0, level - MathF.Max(0, aside) / RampSide), float.Lerp(inside, 0, beyond));
        }
        return null;
    }

    /// <summary>Whether no road and no house may be at a place.</summary>
    public bool Closes(float x, float z) => MathF.Abs(Across(x, z)) < Half + Apart && FromGate(x, z) > -Sides;
}
