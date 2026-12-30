using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>A straight piece of a river or road, with its height and half its width at both ends.</summary>
internal readonly record struct Strip(Vector2 From, Vector2 To, float LevelFrom, float LevelTo, float HalfFrom, float HalfTo)
{
    public float Half(float along) => float.Lerp(HalfFrom, HalfTo, along);
    public float Level(float along) => float.Lerp(LevelFrom, LevelTo, along);
}

/// <summary>
/// The strips of a planet, found quickly from any column. The map knows ways only from point to point, 16 blocks apart;
/// here they are bent and swing to the sides. Thread safe.
/// </summary>
internal sealed class PlanetStrips
{
    /// <summary>Ways swing so many blocks to the sides of the way on the map.</summary>
    private const float Swing = 9;
    private const int SwingLength = 128, PiecesPerPoint = 4;

    private readonly PlanetGrid _grid;
    private readonly Strip[] _strips;
    // Which strips reach into the square around a point: those of point p are _near[_first[p].._first[p + 1]].
    private readonly int[] _first, _near;

    /// <param name="reach">How far from the middle of a strip with this half width it still counts.</param>
    public PlanetStrips(PlanetGrid grid, IEnumerable<Strip> strips, Func<float, float> reach)
    {
        (_grid, _strips) = (grid, [.. strips]);
        _first = new int[grid.Count + 1];
        for (int i = 0; i < _strips.Length; i++) ForPoints(i, point => _first[point + 1]++);
        for (int p = 0; p < grid.Count; p++) _first[p + 1] += _first[p];
        var next = _first[..^1];
        _near = new int[_first[^1]];
        for (int i = 0; i < _strips.Length; i++) ForPoints(i, point => _near[next[point]++] = i);

        void ForPoints(int strip, Action<int> visit)
        {
            var s = _strips[strip];
            float around = reach(MathF.Max(s.HalfFrom, s.HalfTo)) + 1;
            int First(float a, float b) => (int)MathF.Floor((MathF.Min(a, b) - around + grid.Period / 2f) / grid.Spacing);
            int Last(float a, float b) => (int)MathF.Floor((MathF.Max(a, b) + around + grid.Period / 2f) / grid.Spacing);
            for (int row = First(s.From.Y, s.To.Y); row <= Last(s.From.Y, s.To.Y); row++)
            for (int column = First(s.From.X, s.To.X); column <= Last(s.From.X, s.To.X); column++) visit(grid.At(column, row));
        }
    }

    public Strip this[int strip] => _strips[strip];

    /// <summary>The strips that may reach a column.</summary>
    public ReadOnlySpan<int> Near(float x, float z)
    {
        int point = _grid.PointAt(x, z);
        return _near.AsSpan(_first[point], _first[point + 1] - _first[point]);
    }

    /// <summary>How far the middle of a column lies from the middle of a strip, and where <paramref name="along"/> it, 0 to 1.</summary>
    public float Distance(in Strip strip, float x, float z, out float along)
    {
        float period = _grid.Period;
        var at = new Vector2(x + 0.5f, z + 0.5f) - strip.From;
        at -= period * new Vector2(MathF.Round(at.X / period), MathF.Round(at.Y / period));
        var way = strip.To - strip.From;
        along = Math.Clamp(Vector2.Dot(at, way) / MathF.Max(1e-6f, way.LengthSquared()), 0, 1);
        return Vector2.Distance(at, way * along);
    }

    /// <summary>The way from one point to another in blocks, the short one around the planet.</summary>
    public static Vector2 Way(PlanetGrid grid, int from, int to)
    {
        var (columns, rows) = grid.Way(from, to);
        return new Vector2(columns, rows) * grid.Spacing;
    }

    /// <summary>Strips past a point, bent around it: from <paramref name="a"/> towards <paramref name="b"/> to <paramref name="c"/>, all counted from the point.</summary>
    public static IEnumerable<Strip> Bend(PlanetGrid grid, int seed, int point, Vector2 a, Vector2 b, Vector2 c, float levelA, float levelC, float halfA, float halfC)
    {
        var middle = Middle(grid, point);
        var from = Swung(grid, seed, middle + a);
        for (int i = 1; i <= PiecesPerPoint; i++)
        {
            float t0 = (i - 1f) / PiecesPerPoint, t = (float)i / PiecesPerPoint, o = 1 - t;
            var to = Swung(grid, seed, middle + o * o * a + 2 * o * t * b + t * t * c);
            yield return new Strip(from, to, float.Lerp(levelA, levelC, t0), float.Lerp(levelA, levelC, t), float.Lerp(halfA, halfC, t0), float.Lerp(halfA, halfC, t));
            from = to;
        }
    }

    public static Vector2 Middle(PlanetGrid grid, int point) =>
        new((grid.Column(point) + 0.5f) * grid.Spacing - grid.Period / 2f, (grid.Row(point) + 0.5f) * grid.Spacing - grid.Period / 2f);

    /// <summary>
    /// Moves every place a little, neighbours nearly alike, so all strips still meet. Rivers and roads move together, so
    /// a road beside a river stays beside it.
    /// </summary>
    public static Vector2 Swung(PlanetGrid grid, int seed, Vector2 at)
    {
        int period = grid.Period;
        float u = at.X / period + 0.5f, v = at.Y / period + 0.5f;
        return at + Swing * new Vector2(PlanetNoise.Fractal(u, v, period / SwingLength, 2, seed + 960), PlanetNoise.Fractal(u, v, period / SwingLength, 2, seed + 961));
    }
}
