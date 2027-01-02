using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What a rim makes of a column.</summary>
/// <param name="Deep">Blocks from the foot of the rim inwards; at most 0 outside of it.</param>
/// <param name="Low">The ceiling of a cave through the rim, with <paramref name="High"/> as the ground above it; below it where there is none.</param>
internal readonly record struct RimColumn(float Height, float Deep, bool Bare, float Low, float High);

/// <summary>
/// A closed rim of cliffs around the start (<see cref="RimLine"/>), so that nobody simply walks to places meant for later.
/// No road crosses it but at its gates, and rivers vanish in the rock. A rim without gates has a few hidden ways instead:
/// over it (a cleft up) or through it (a winding cave).
/// Each rim hides the step between two heights of the land (<see cref="PlanetAtlas.LiftAt"/>): the one around the start is a
/// cliff on that side alone, with the middle lands level behind its edge; the far one is a wall towards them and falls off behind it.
/// All of it follows from the line and the map. Cannot change, so every thread may read it.
/// </summary>
internal sealed class PlanetRim
{
    private const float Half = RimLine.Half;
    // Three cliffs, each too high to jump, with ledges between them. Each goes up at most to the top of the rim.
    private static readonly (float From, float Height)[] StartCliffs = [(0, 30), (16, 27), (32, 23)], FarCliffs = [(0, 30), (16, 38), (32, 42)];
    /// <summary>The far rim stands so much higher than the middle lands, which is its first cliff.</summary>
    private const float Wall = 30;
    // The start rim does so only where water ends at it, or the rock in which it vanishes would be missing.
    private const float Dam = 14, DamFrom = 90, DamFull = 50;
    // Sheer: on a slanted face beside a steep mountain one could go up along a line of equal height.
    private const float CliffWidth = 1.4f, LedgeNoise = 4, TopNoise = 6, Wave = 12, Rough = 3;
    private const int WaveLength = 200;
    /// <summary>Rivers run so far into the rock before it ends them.</summary>
    public const float Grotto = 14;

    private const int WaysWanted = 5;
    private const float WaysApart = 700, Mouth = Half + 14, FromWater = 34, SteepestWay = 0.5f;
    private const int CellBits = 5;

    private readonly PlanetGrid _grid;
    private readonly int _seed;
    private readonly RimLine _line;
    private readonly Func<float, float, float> _depth, _lift, _room;
    private readonly (float From, float Height)[] _cliffs;
    private readonly Dictionary<(int, int), List<Piece>> _pieces = [];

    /// <summary>A short straight piece of a way.</summary>
    /// <param name="Roof">How high the cave is; 0 under the open sky.</param>
    /// <param name="Own">0..1, how much the ground keeps its own height, where a way comes out on the rim.</param>
    private readonly record struct Piece(Vector2 From, Vector2 To, float LevelFrom, float LevelTo, float Half, float Roof, float OwnFrom, float OwnTo);

    /// <summary>A hidden way to the other side.</summary>
    /// <param name="Cave">Through the rim instead of over it.</param>
    /// <param name="Inner">Its mouth on the side of the start, in blocks, and <paramref name="Outer"/> the other one.</param>
    public readonly record struct Way(bool Cave, Vector2 Inner, Vector2 Outer);

    /// <param name="height">The ground without the lift of the middle lands.</param>
    /// <param name="lift">How much is added to it.</param>
    /// <param name="depth">How deep the sea or a lake is at a block; 0 on land.</param>
    /// <param name="room">Blocks to the next water, road or settlement around a block.</param>
    public PlanetRim(PlanetGrid grid, int seed, RimLine line, Func<float, float, float> depth, Func<float, float, float> height, Func<float, float, float> lift, Func<float, float, float> room)
    {
        (_grid, _seed, _line, _depth, _lift, _room) = (grid, seed, line, depth, lift, room);
        _cliffs = line.Shape.AtCities ? FarCliffs : StartCliffs;
        Ways = line.Shape.AtCities ? [] : Open(height, room);
    }

    public RimLine Line => _line;
    public IReadOnlyList<Way> Ways { get; }

    // ---- The rim ----

    private static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private float Noise(float x, float z, int length, int layers, int salt) =>
        PlanetNoise.Fractal((x + _grid.Period / 2f) / _grid.Period, (z + _grid.Period / 2f) / _grid.Period, _grid.Period / length, layers, _seed + salt);

    /// <summary>Shapes a column of the rim whose ground lies at <paramref name="height"/> without it and without the lift, which the result has. False outside of it.</summary>
    public bool Shape(float x, float z, float height, out RimColumn column)
    {
        column = default;
        float across = _line.Across(x, z);
        if (MathF.Abs(across) > Half + Wave + Rough) return false;
        // A gate is a canyon between the same cliffs. It closes over water as well, so there is no end one could go around.
        float deep = MathF.Min(Half - MathF.Abs(across + Wave * Noise(x, z, WaveLength, 1, 850)), _line.FromGate(x, z)) + Rough * Noise(x, z, 24, 2, 851);
        if (deep <= 0) return false;

        float ground = height + _lift(x, z), depth = _depth(x, z), rise = height + PlanetAtlas.MiddleLift + Crest(x, z) - ground, lift = 0;
        bool bare = false;
        for (int i = 0; i < _cliffs.Length && lift < rise - 0.5f; i++)
        {
            float into = deep - _cliffs[i].From - (i == 0 ? 0 : LedgeNoise * Noise(x, z, 64, 1, 852 + i));
            if (into <= 0) continue;
            lift += MathF.Min(_cliffs[i].Height, rise - lift) * Smooth(0, CliffWidth, into);
            bare |= into < CliffWidth + 1.5f;
        }
        float top = Smooth(40, 52, deep);
        if (top > 0)
        {
            lift += top * TopNoise * Noise(x, z, 72, 2, 855);
            bare |= Noise(x, z, 48, 2, 856) > 0.22f;
        }
        // Out of a sea or lake it rises from the surface.
        float raised = ground + lift + depth * Smooth(0, CliffWidth, deep);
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
        level = float.Lerp(MathF.Max(ground, 0), level, Smooth(0, 10, deep));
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

    // How far the top stands above the middle lands.
    private float Crest(float x, float z) => _line.Shape.AtCities ? Wall : Dam * (1 - Smooth(DamFull, DamFrom, _room(x, z)));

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
    // Up from the foot to the top, which is as high as the land behind it.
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
            var end = up[^1];
            var behind = World(angle + side * Cleft[^1].X / _line.Radius(angle, out _), Mouth);
            if (room(behind.X, behind.Y) <= from) return;
            float to = height(end.X, end.Y) + PlanetAtlas.MiddleLift + Crest(end.X, end.Y) + TopNoise * Noise(end.X, end.Y, 72, 2, 855);
            if (MathF.Abs(to - Ground(up[0])) > SteepestWay * Length(up)) return;
            Lay(up, Ground(up[0]), to, 3, 0, true);
            ways.Add(new Way(false, up[0], behind));
        }

        bool IsNearOther(Vector2 at) => ways.Any(w => Apart(w.Inner, at) < WaysApart || Apart(w.Outer, at) < WaysApart / 2);
        float Apart(Vector2 a, Vector2 b) => MathF.Sqrt(MathF.Pow(Short(a.X - b.X), 2) + MathF.Pow(Short(a.Y - b.Y), 2));
        float Ground(Vector2 at) => MathF.Max(1, height(at.X, at.Y)) + _lift(at.X, at.Y);
        bool Fits(List<Vector2> line, float from) => line.All(at => room(at.X, at.Y) > from) && height(line[0].X, line[0].Y) > 2 && height(line[^1].X, line[^1].Y) > 2;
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
