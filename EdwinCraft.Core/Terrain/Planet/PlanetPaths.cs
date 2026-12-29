using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// The roads and trails of a planet as blocks need them: how they cut into slopes, so that one can walk them without a
/// jump, and which columns are paved. Around an outpost the ground is level. Thread safe.
/// </summary>
internal sealed class PlanetPaths
{
    private const float RoadHalf = 1.8f, TrailHalf = 1.2f;
    /// <summary>Half the width of the level ground around an outpost.</summary>
    private const float YardHalf = 11;
    /// <summary>Beside a path the ground returns to its own height over this many blocks, over more where it was cut deep.</summary>
    private const float Shoulder = 5, MostExtra = 9, ExtraPerBlock = 0.8f;
    /// <summary>Blocks up per block of way.</summary>
    private const float Steepest = 0.6f;
    /// <summary>Paths keep out of the beach.</summary>
    private const float LowestLevel = 2.6f;
    private const int Smoothings = 6, Flattenings = 40;

    private readonly PlanetStrips _strips;
    // From this strip on, they are yards.
    private readonly int _firstYard;

    /// <param name="ground">The height of the ground without paths.</param>
    public PlanetPaths(PlanetAtlas atlas, Func<float, float, float> ground)
    {
        var grid = atlas.Grid;
        // Roads share pieces of their way; the wider one counts.
        var ways = new Dictionary<(int A, int B), float>();
        foreach (var road in atlas.Roads.OrderBy(r => r.Trail))
            for (int i = 1; i < road.Points.Length; i++)
                ways.TryAdd((Math.Min(road.Points[i - 1], road.Points[i]), Math.Max(road.Points[i - 1], road.Points[i])), road.Trail ? TrailHalf : RoadHalf);
        var beside = new Dictionary<int, List<(int Point, float Half)>>();
        void Join(int from, int to, float half)
        {
            if (!beside.TryGetValue(from, out var list)) beside[from] = list = [];
            list.Add((to, half));
        }
        foreach (var ((a, b), half) in ways)
        {
            Join(a, b, half);
            Join(b, a, half);
        }

        var levels = Levels(grid, ways.Keys, beside, point =>
        {
            var at = PlanetStrips.Swung(grid, atlas.Seed, PlanetStrips.Middle(grid, point));
            return MathF.Max(LowestLevel, ground(at.X, at.Y));
        });
        var strips = new List<Strip>();
        foreach (var (point, next) in beside)
        {
            Vector2 Half(int to) => PlanetStrips.Way(grid, point, to) / 2;
            float Between(int to) => (levels[point] + levels[to]) / 2;
            if (next is [var a, var b])
                strips.AddRange(PlanetStrips.Bend(grid, atlas.Seed, point, Half(a.Point), Vector2.Zero, Half(b.Point), Between(a.Point), Between(b.Point), a.Half, b.Half));
            else
                foreach (var (to, half) in next)
                    strips.AddRange(PlanetStrips.Bend(grid, atlas.Seed, point, Vector2.Zero, Half(to) / 2, Half(to), levels[point], Between(to), half, half));
        }
        _firstYard = strips.Count;
        foreach (var place in atlas.Places.Where(p => p.Kind == PlaceKind.Outpost && levels.ContainsKey(p.Point)))
        {
            var at = PlanetStrips.Swung(grid, atlas.Seed, PlanetStrips.Middle(grid, place.Point));
            strips.Add(new Strip(at, at, levels[place.Point], levels[place.Point], YardHalf, YardHalf));
        }
        _strips = new PlanetStrips(grid, strips, half => half + Shoulder + MostExtra);
    }

    private static Dictionary<int, float> Levels(PlanetGrid grid, IEnumerable<(int A, int B)> ways, Dictionary<int, List<(int Point, float Half)>> beside, Func<int, float> ground)
    {
        var levels = beside.Keys.ToDictionary(p => p, ground);
        for (int i = 0; i < Smoothings; i++)
        {
            var before = new Dictionary<int, float>(levels);
            foreach (var (point, next) in beside) levels[point] = (before[point] + next.Average(n => before[n.Point])) / 2;
        }
        for (int i = 0; i < Flattenings; i++)
        {
            bool changed = false;
            foreach (var (a, b) in ways)
            {
                float rise = levels[b] - levels[a], too = MathF.Abs(rise) - Steepest * grid.Distance(a, b);
                if (too <= 0.01f) continue;
                float move = MathF.CopySign(too / 2, rise);
                (levels[a], levels[b], changed) = (levels[a] + move, levels[b] - move, true);
            }
            if (!changed) break;
        }
        return levels;
    }

    /// <summary>Whether a column may lie on or beside a path; the others need no further question.</summary>
    public bool IsNear(float x, float z) => !_strips.Near(x, z).IsEmpty;

    /// <summary>Changes the height of the ground at a column and how much rock may move it, and tells whether the column is paved.</summary>
    public bool Shape(float x, float z, ref float height, ref float rock)
    {
        // Not into the sea.
        if (height < 1) return false;
        float nearest = float.MaxValue, level = 0;
        bool paved = false;
        foreach (int i in _strips.Near(x, z))
        {
            var strip = _strips[i];
            float edge = _strips.Distance(strip, x, z, out float along) - strip.Half(along);
            paved |= edge < 0 && i < _firstYard;
            if (edge < nearest) (nearest, level) = (edge, strip.Level(along));
        }
        float shoulder = Shoulder + MathF.Min(MostExtra, ExtraPerBlock * MathF.Abs(height - level));
        if (nearest >= shoulder) return false;
        float back = Math.Clamp((nearest - 0.7f) / (shoulder - 0.7f), 0, 1);
        back = back * back * (3 - 2 * back);
        height = float.Lerp(level, height, back);
        rock *= back;
        return paved;
    }

    /// <summary>Whether a column is paved, or at most <paramref name="wider"/> blocks beside it.</summary>
    public bool IsOn(float x, float z, float wider)
    {
        foreach (int i in _strips.Near(x, z))
        {
            if (i >= _firstYard) continue;
            var strip = _strips[i];
            if (_strips.Distance(strip, x, z, out float along) - strip.Half(along) < wider) return true;
        }
        return false;
    }
}
