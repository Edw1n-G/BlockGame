using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What a rim makes of a column.</summary>
/// <param name="Deep">Blocks from the foot of the rim inwards; at most 0 outside of it.</param>
/// <param name="Low">The ceiling of a cave through the rim, with <paramref name="High"/> as the ground above it; below it where there is none.</param>
internal readonly record struct RimColumn(float Height, float Deep, bool Bare, float Low, float High);

/// <summary>
/// A closed rim of cliffs around the start (<see cref="RimLine"/>), so that nobody simply walks to places meant for later.
/// No road crosses it but at its gates, and rivers vanish in the rock. A rim without gates has a few hidden ways instead:
/// over it (a cleft up, and another one down elsewhere) or through it (a winding cave).
/// All of it follows from the line and the map. Cannot change, so every thread may read it.
/// </summary>
internal sealed class PlanetRim
{
    private const float Half = RimLine.Half;
    // Three cliffs, each too high to jump, with ledges between them.
    private static readonly (float From, float Height)[] Cliffs = [(0, 30), (16, 27), (32, 23)];
    // Sheer: on a slanted face beside a steep mountain one could go up along a line of equal height.
    private const float CliffWidth = 1.4f, LedgeNoise = 4, TopHeight = 80, TopNoise = 6, Wave = 12, Rough = 3;
    private const int WaveLength = 200;
    /// <summary>Rivers run so far into the rock before it ends them.</summary>
    public const float Grotto = 14;
    // In the sea it ends as a headland so far from the coast.
    private const float HeadlandFrom = 90, HeadlandTo = 260, BluntEnd = 24;

    private const int WaysWanted = 5;
    private const float WaysApart = 700, Mouth = Half + 14, FromWater = 34, SteepestWay = 0.5f;
    private const int CellBits = 5;

    private readonly PlanetGrid _grid;
    private readonly int _seed;
    private readonly RimLine _line;
    private readonly float[] _offshore;
    private readonly Dictionary<(int, int), List<Piece>> _pieces = [];

    /// <summary>A short straight piece of a way.</summary>
    /// <param name="Roof">How high the cave is; 0 under the open sky.</param>
    /// <param name="Own">0..1, how much the ground keeps its own height, where a way comes out on the rim.</param>
    private readonly record struct Piece(Vector2 From, Vector2 To, float LevelFrom, float LevelTo, float Half, float Roof, float OwnFrom, float OwnTo);

    /// <summary>A hidden way to the other side.</summary>
    /// <param name="Cave">Through the rim instead of over it.</param>
    /// <param name="Inner">Its mouth on the side of the start, in blocks, and <paramref name="Outer"/> the other one.</param>
    public readonly record struct Way(bool Cave, Vector2 Inner, Vector2 Outer);

    /// <param name="height">The ground at the points of the grid.</param>
    /// <param name="room">Blocks to the next water, road or settlement around a block.</param>
    public PlanetRim(PlanetGrid grid, int seed, RimLine line, Func<int, bool> isSea, Func<float, float, float> height, Func<float, float, float> room)
    {
        (_grid, _seed, _line) = (grid, seed, line);
        _offshore = Offshore(isSea);
        Ways = line.Shape.AtCities ? [] : Open(height, room);
    }

    public RimLine Line => _line;
    public IReadOnlyList<Way> Ways { get; }

    // Blocks from every point of the sea to the coast.
    private float[] Offshore(Func<int, bool> isSea)
    {
        var far = new float[_grid.Count];
        for (int p = 0; p < far.Length; p++) far[p] = isSea(p) ? float.MaxValue : 0;
        for (int round = 0; round < 2; round++)
        {
            for (int p = 0; p < far.Length; p++) Near(p);
            for (int p = far.Length - 1; p >= 0; p--) Near(p);
        }
        return far;

        void Near(int p)
        {
            if (far[p] == 0) return;
            for (int d = 0; d < 8; d++) far[p] = MathF.Min(far[p], far[_grid.Next(p, d)] + _grid.Step(d));
        }
    }

    // ---- The rim ----

    private static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private float Noise(float x, float z, int length, int layers, int salt) =>
        PlanetNoise.Fractal((x + _grid.Period / 2f) / _grid.Period, (z + _grid.Period / 2f) / _grid.Period, _grid.Period / length, layers, _seed + salt);

    /// <summary>Shapes a column of the rim whose ground lies at <paramref name="height"/> without it. False outside of it.</summary>
    public bool Shape(float x, float z, float height, out RimColumn column)
    {
        column = default;
        float across = _line.Across(x, z);
        if (MathF.Abs(across) > Half + Wave + Rough) return false;
        float half = Half * Smooth(HeadlandTo, HeadlandFrom, _grid.Sample(_offshore, x, z)) * Smooth(0, 1, _line.Whole(x, z));
        // It ends at a wall, not in a point one could walk up from.
        if (half < BluntEnd) return false;
        float deep = half - MathF.Abs(across + Wave * Noise(x, z, WaveLength, 1, 850)) + Rough * Noise(x, z, 24, 2, 851) * MathF.Min(1, half / 20);
        if (deep <= 0) return false;

        float lift = 0;
        bool bare = false;
        for (int i = 0; i < Cliffs.Length; i++)
        {
            float into = deep - Cliffs[i].From - (i == 0 ? 0 : LedgeNoise * Noise(x, z, 64, 1, 852 + i));
            if (into <= 0) continue;
            lift += Cliffs[i].Height * Smooth(0, CliffWidth, into);
            bare |= into < CliffWidth + 1.5f;
        }
        float top = Smooth(40, 52, deep);
        if (top > 0)
        {
            lift += top * TopNoise * Noise(x, z, 72, 2, 855);
            bare |= Noise(x, z, 48, 2, 856) > 0.22f;
        }
        // Out of the sea it rises from the surface.
        float raised = height + lift + MathF.Max(0, -height) * Smooth(0, CliffWidth, deep);
        column = new RimColumn(raised, deep, bare, float.PositiveInfinity, float.NegativeInfinity);

        if (!_pieces.TryGetValue(Cell(x, z), out var near)) return true;
        float nearest = 0;
        Piece piece = default;
        float along = 0;
        float ragged = 1 + 0.25f * Noise(x, z, 16, 1, 857);
        foreach (var other in near)
        {
            float edge = Distance(other, x, z, out float t) - other.Half * ragged;
            if (edge < nearest) (nearest, piece, along) = (edge, other, t);
        }
        if (nearest >= 0) return true;
        float level = float.Lerp(piece.LevelFrom, piece.LevelTo, along);
        level = float.Lerp(level, raised, float.Lerp(piece.OwnFrom, piece.OwnTo, along));
        // Its mouth goes over into the ground in front of the rim.
        level = float.Lerp(MathF.Max(height, 0), level, Smooth(0, 10, deep));
        float ceiling = float.PositiveInfinity;
        if (piece.Roof > 0)
        {
            float round = Math.Clamp(-nearest / piece.Half, 0, 1);
            ceiling = level + piece.Roof * (0.55f + 0.45f * MathF.Sqrt(round)) + 1.2f * Noise(x, z, 12, 1, 858);
        }
        column = ceiling < raised - 3
            ? new RimColumn(level, deep, true, ceiling, raised)
            : new RimColumn(level, deep, true, float.PositiveInfinity, float.NegativeInfinity);
        return true;
    }

    private (int, int) Cell(float x, float z)
    {
        float period = _grid.Period;
        int cells = (int)period >> CellBits;
        return ((int)MathF.Floor((x + period / 2) / (1 << CellBits)) & cells - 1, (int)MathF.Floor((z + period / 2) / (1 << CellBits)) & cells - 1);
    }

    private float Distance(in Piece piece, float x, float z, out float along)
    {
        float period = _grid.Period;
        var at = new Vector2(x + 0.5f, z + 0.5f) - piece.From;
        at -= period * new Vector2(MathF.Round(at.X / period), MathF.Round(at.Y / period));
        var way = piece.To - piece.From;
        along = Math.Clamp(Vector2.Dot(at, way) / MathF.Max(1e-6f, way.LengthSquared()), 0, 1);
        return Vector2.Distance(at, way * along);
    }

    // ---- The ways ----

    // In blocks along the rim and across it, away from the start.
    private static readonly Vector2[] Cave =
        [new(0, -Mouth), new(0, -60), new(10, -44), new(78, -40), new(122, -18), new(84, 2), new(20, -12), new(-62, -14), new(-112, 10), new(-60, 26), new(20, 18), new(74, 34), new(66, 58), new(64, Mouth)];
    // Ends nobody gets out at, from a point of the cave.
    private static readonly (int From, Vector2[] Way)[] DeadEnds = [(4, [new(168, -26), new(214, -4), new(206, 22)]), (8, [new(-164, 22), new(-196, -6)]), (11, [new(132, 30), new(170, 40)])];
    private const int Hall = 6;
    // Up from the foot to the top.
    private static readonly Vector2[] Cleft = [new(0, -Mouth), new(2, -54), new(26, -43), new(110, -45), new(190, -41), new(224, -28), new(216, -4)];

    private List<Way> Open(Func<float, float, float> height, Func<float, float, float> room)
    {
        var ways = new List<Way>();
        int directions = _line.Shape.Directions;
        // Should water or people leave no place, a way between them is better than none.
        foreach (float from in new[] { FromWater, FromWater / 3 })
        {
            int first = (int)(PlanetNoise.Random(0, 0, _seed + 860) * directions);
            for (int i = 0; i < directions && ways.Count < WaysWanted; i++)
            {
                // Jumps around the rim, as 97 and the number of directions share no factor.
                float angle = (first + i * 97 & directions - 1) * MathF.Tau / directions;
                bool cave = ways.Count % 2 == 0;
                float side = PlanetNoise.Random(i, 1, _seed + 861) < 0.5f ? -1 : 1;
                if (cave) Dig(angle, side, from);
                else Climb(angle, side, from);
            }
            if (ways.Count > 1) break;
        }
        return ways;

        void Dig(float angle, float side, float from)
        {
            var line = Course(angle, Cave, side, 1);
            if (!Fits(line, from) || IsNearOther(line[0]) || IsNearOther(line[^1])) return;
            float low = Ground(line[0]), high = Ground(line[^1]), length = Length(line);
            if (MathF.Abs(high - low) > SteepestWay * length) return;
            Lay(line, low, high, 3, 7, false);
            float hallAt = Length(line[..(line.Count * Hall / (Cave.Length - 1))]) / length;
            var hall = line[line.Count * Hall / (Cave.Length - 1)];
            Keep(new Piece(hall, hall + new Vector2(6, 4), float.Lerp(low, high, hallAt), float.Lerp(low, high, hallAt), 11, 17, 0, 0));
            foreach (var (at, end) in DeadEnds)
            {
                var branch = Course(angle, [Cave[at], .. end], side, 1);
                int joint = Enumerable.Range(0, line.Count).MinBy(i => Vector2.DistanceSquared(line[i], branch[0]));
                float level = float.Lerp(low, high, Length(line[..(joint + 1)]) / length);
                Lay(branch, level, level + 3, 2.6f, 6, false);
            }
            ways.Add(new Way(true, line[0], line[^1]));
        }

        void Climb(float angle, float side, float from)
        {
            var up = Course(angle, Cleft, side, 1);
            if (!Fits(up, from) || IsNearOther(up[0])) return;
            float around = _line.Radius(angle, out _);
            // Down again so far along the rim that one has to look for it.
            for (float further = 480; further <= 900; further += 60)
            {
                float there = angle + side * further / around;
                var down = Course(there, Cleft, side, -1);
                if (!Fits(down, from) || IsNearOther(down[0]) || !IsOnLand(angle, there)) continue;
                if (!Rise(up, out float upTo) || !Rise(down, out float downTo)) return;
                Lay(up, Ground(up[0]), upTo, 3, 0, true);
                Lay(down, Ground(down[0]), downTo, 3, 0, true);
                ways.Add(new Way(false, up[0], down[0]));
                return;
            }
        }

        bool Rise(List<Vector2> line, out float to)
        {
            to = height(line[^1].X, line[^1].Y) + TopHeight + TopNoise * Noise(line[^1].X, line[^1].Y, 72, 2, 855);
            return MathF.Abs(to - Ground(line[0])) < SteepestWay * Length(line);
        }

        bool IsOnLand(float a, float b)
        {
            for (float t = 0; t <= 1; t += 0.05f)
                if (World(float.Lerp(a, b, t), 0) is var at && _grid.Sample(_offshore, at.X, at.Y) > 0) return false;
            return true;
        }

        bool IsNearOther(Vector2 at) => ways.Any(w => Apart(w.Inner, at) < WaysApart || Apart(w.Outer, at) < WaysApart / 2);
        float Apart(Vector2 a, Vector2 b) => MathF.Sqrt(MathF.Pow(Short(a.X - b.X), 2) + MathF.Pow(Short(a.Y - b.Y), 2));
        float Ground(Vector2 at) => MathF.Max(1, height(at.X, at.Y));
        bool Fits(List<Vector2> line, float from) => line.All(at => _grid.Sample(_offshore, at.X, at.Y) <= 0 && room(at.X, at.Y) > from) && Ground(line[0]) > 2 && Ground(line[^1]) > 2;
    }

    private float Short(float way) => way - _grid.Period * MathF.Round(way / _grid.Period);

    private static float Length(List<Vector2> line)
    {
        float length = 0;
        for (int i = 1; i < line.Count; i++) length += Vector2.Distance(line[i - 1], line[i]);
        return length;
    }

    /// <summary>A place on the rim, <paramref name="across"/> blocks beyond its line.</summary>
    private Vector2 World(float angle, float across)
    {
        float radius = _line.Radius(angle, out float change);
        var (sin, cos) = MathF.SinCos(angle);
        Vector2 outwards = new(cos, sin), around = new(-sin, cos);
        var on = _line.Middle + radius * outwards;
        across -= Wave * Noise(on.X, on.Y, WaveLength, 1, 850);
        return on + across * Vector2.Normalize(outwards - change / radius * around);
    }

    // A way in blocks, bent and a little crooked.
    private List<Vector2> Course(float angle, Vector2[] way, float side, float outwards)
    {
        const int pieces = 8;
        float radius = _line.Radius(angle, out _);
        var line = new List<Vector2>();
        for (int i = 0; i < way.Length - 1; i++)
            for (int j = 0; j < pieces; j++) line.Add(Place(Bent(way[Math.Max(0, i - 1)], way[i], way[i + 1], way[Math.Min(way.Length - 1, i + 2)], j / (float)pieces)));
        line.Add(Place(way[^1]));
        return line;

        Vector2 Place(Vector2 at)
        {
            var place = World(angle + side * at.X / radius, at.Y * outwards);
            return place + 3 * new Vector2(Noise(place.X, place.Y, 40, 1, 862), Noise(place.X, place.Y, 40, 1, 863));
        }
    }

    // Catmull-Rom, from b to c.
    private static Vector2 Bent(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t) =>
        b + t / 2 * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));

    private void Lay(List<Vector2> line, float from, float to, float half, float roof, bool comesOut)
    {
        float length = Length(line), at = 0;
        for (int i = 1; i < line.Count; i++)
        {
            float next = at + Vector2.Distance(line[i - 1], line[i]);
            Keep(new Piece(line[i - 1], line[i], float.Lerp(from, to, at / length), float.Lerp(from, to, next / length), half, roof, Own(at), Own(next)));
            at = next;
        }

        float Own(float along) => comesOut ? Smooth(length - 24, length - 4, along) : 0;
    }

    private void Keep(Piece piece)
    {
        float reach = piece.Half * 1.3f + 1;
        Vector2 low = Vector2.Min(piece.From, piece.To) - new Vector2(reach), high = Vector2.Max(piece.From, piece.To) + new Vector2(reach);
        const int size = 1 << CellBits;
        for (float x = MathF.Floor(low.X / size) * size; x <= high.X; x += size)
        for (float z = MathF.Floor(low.Y / size) * size; z <= high.Y; z += size)
        {
            var cell = Cell(x, z);
            if (!_pieces.TryGetValue(cell, out var list)) _pieces[cell] = list = [];
            list.Add(piece);
        }
    }
}
