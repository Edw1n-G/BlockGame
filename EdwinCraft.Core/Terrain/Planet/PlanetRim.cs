using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What a rim makes of a column.</summary>
/// <param name="Deep">Blocks from the foot of the rim inwards; at most 0 outside of it.</param>
/// <param name="Low">The lower side of the rock that hangs over the foot of the cliff, with <paramref name="High"/> as its edge; below it where none does.</param>
internal readonly record struct RimColumn(float Height, float Deep, bool Bare, float Low, float High);

/// <summary>
/// A closed rim of cliffs around the start (<see cref="RimLine"/>), so that nobody simply walks to places meant for later.
/// No road crosses it but at its gates, and rivers vanish in the rock. A rim without gates has a few climbs instead
/// (<see cref="Way"/>), besides the labyrinths inside of it.
/// Each rim hides the step between two heights of the land (<see cref="PlanetAtlas.LiftAt"/>): the one around the start is a
/// single cliff on that side alone, with the middle lands level behind its edge; the far one is a wall towards them and falls off behind it.
/// All of it follows from the line and the map. Cannot change, so every thread may read it.
/// </summary>
internal sealed class PlanetRim
{
    private const float Half = RimLine.Half;
    // Three cliffs of the far rim, each too high to jump, with ledges between them. Each goes up at most to the top of the rim.
    private static readonly (float From, float Height)[] FarCliffs = [(0, 30), (16, 44), (32, 52)];
    // The start rim is one cliff with buttresses. Here it is sheer, there its foot is hollowed out so far, up to these parts of its height.
    // Above that it is sheer as well: a face that leans over as a whole would have dark spots, as light from the sky comes through large cells.
    private const float Overhang = 18, LeastOverhang = 4, LeastRoof = 4, LowHollow = 0.3f, HighHollow = 0.65f, Buttress = 5;
    private const int OverhangLength = 260, ButtressLength = 52;
    /// <summary>The start rim is at least so high, even beside a mountain.</summary>
    private const float LeastCliff = 45;
    // Between these distances beyond the line its top goes over from an even height along the edge into the land behind. Nearer, that is mixed with the land below.
    private const float EdgeTo = 32, LandFrom = 54;
    /// <summary>The far rim stands so much higher than the middle lands, which is its first cliff.</summary>
    private const float Wall = 30;
    // The start rim does so only where water ends at it, or the rock in which it vanishes would be missing.
    private const float Dam = 14, DamFrom = 90, DamFull = 50;
    // Sheer: on a slanted face beside a steep mountain one could go up along a line of equal height.
    private const float CliffWidth = 1.4f, LedgeNoise = 4, TopNoise = 6, Wave = 12, Rough = 3;
    private const int WaveLength = 200;
    /// <summary>Rivers run so far into the rock before it ends them.</summary>
    public const float Grotto = 14;

    private const int WaysWanted = 2;
    private const float WaysApart = 900, Mouth = Half + 14, FromWater = 34;
    // The canyon of a climb, and the ledge in it: on one side, from so far beside the middle.
    private const float CanyonHalf = 5.5f, LedgeFrom = 1.5f;
    // The ledge is broken through every so many blocks, too wide to step over, level on both sides of the gap.
    private const float GapEvery = 42, GapHalf = 1.4f, LevelAtGap = 6, SteepestLedge = 0.65f, ComesOut = 24;
    /// <summary>The ledge begins to rise so far behind the mouth, where the floor no longer goes over into the ground in front.</summary>
    private const float Lead = 30;
    private const int CellBits = 5;

    private readonly PlanetGrid _grid;
    private readonly int _seed;
    private readonly RimLine _line;
    private readonly Func<float, float, float> _depth, _lift, _room;
    // Per direction of the line, how high the land behind the start rim lies; empty for the far one.
    private readonly float[] _edge = [];
    private readonly Dictionary<(int, int), List<Piece>> _pieces = [];

    /// <summary>A ledge up through a canyon that is open above.</summary>
    /// <param name="From">The height of the floor of the canyon, where the ledge begins, and <paramref name="To"/> where it comes out.</param>
    private sealed record Climb(float From, float To, float Length)
    {
        private readonly int _parts = Math.Max(1, (int)MathF.Round(Length / GapEvery));

        /// <summary>How high the ledge lies so many blocks from its beginning.</summary>
        public float Level(float along)
        {
            float part = Length / _parts, at = Math.Clamp(along / part, 0, _parts), full = MathF.Min(MathF.Floor(at), _parts - 1);
            return float.Lerp(From, To, (full + Math.Clamp(((at - full) * part - LevelAtGap) / (part - 2 * LevelAtGap), 0, 1)) / _parts);
        }

        public bool IsGap(float along)
        {
            float part = Length / _parts, nearest = MathF.Round(along / part);
            return nearest > 0 && nearest < _parts && MathF.Abs(along - nearest * part) < GapHalf;
        }

        /// <summary>0..1, how far the ledge has gone over into the ground it comes out on.</summary>
        public float Out(float along) => Smooth(Length - ComesOut, Length - 4, along);
    }

    /// <summary>A short straight piece of a climb, and how far along it begins and ends.</summary>
    private readonly record struct Piece(Climb Climb, Vector2 From, Vector2 To, float AlongFrom, float AlongTo);

    /// <summary>A way for the player to the other side, which takes some skill.</summary>
    /// <param name="Inner">Its mouth on the side of the start, in blocks, and <paramref name="Outer"/> a place behind its other end.</param>
    public readonly record struct Way(Vector2 Inner, Vector2 Outer);

    /// <param name="height">The ground without the lift of the middle lands.</param>
    /// <param name="lift">How much is added to it.</param>
    /// <param name="depth">How deep the sea or a lake is at a block; 0 on land.</param>
    /// <param name="room">Blocks to the next water, road or settlement around a block.</param>
    public PlanetRim(PlanetGrid grid, int seed, RimLine line, Func<float, float, float> depth, Func<float, float, float> height, Func<float, float, float> lift, Func<float, float, float> room)
    {
        (_grid, _seed, _line, _depth, _lift, _room) = (grid, seed, line, depth, lift, room);
        if (line.Shape.AtCities)
        {
            Ways = [];
            return;
        }
        _edge = new float[line.Shape.Directions];
        for (int i = 0; i < _edge.Length; i++)
        {
            float sum = 0;
            const int samples = 4;
            for (int j = 0; j < samples; j++) sum += World(i * MathF.Tau / _edge.Length, LandFrom + Wave + j * 12) is var at ? MathF.Max(0, height(at.X, at.Y) + depth(at.X, at.Y)) : 0;
            _edge[i] = sum / samples + PlanetAtlas.MiddleLift;
        }
        Ways = Open(height, room);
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
        if (MathF.Abs(across) > Half + Wave + Rough + Buttress) return false;
        // A gate is a canyon between the same cliffs. It closes over water as well, so there is no end one could go around.
        float deep = MathF.Min(Half - MathF.Abs(across + Wave * Noise(x, z, WaveLength, 1, 850)), _line.FromGate(x, z)) + Rough * Noise(x, z, 24, 2, 851);
        if (!_line.Shape.AtCities && across < 0) deep += Buttress * Noise(x, z, ButtressLength, 2, 866);
        if (deep <= 0) return false;

        if (_line.Shape.AtCities) Terrace(x, z, height, deep, out column);
        else Cliff(x, z, height, across, deep, out column);
        return true;
    }

    // The far rim.
    private void Terrace(float x, float z, float height, float deep, out RimColumn column)
    {
        float ground = height + _lift(x, z), rise = height + PlanetAtlas.MiddleLift + Wall - ground, lift = 0;
        bool bare = false;
        for (int i = 0; i < FarCliffs.Length && lift < rise - 0.5f; i++)
        {
            float into = deep - FarCliffs[i].From - (i == 0 ? 0 : LedgeNoise * Noise(x, z, 64, 1, 852 + i));
            if (into <= 0) continue;
            lift += MathF.Min(FarCliffs[i].Height, rise - lift) * Smooth(0, CliffWidth, into);
            bare |= into < CliffWidth + 1.5f;
        }
        lift += Top(x, z, deep, ref bare);
        // Out of a sea or lake it rises from the surface.
        column = new RimColumn(ground + lift + _depth(x, z) * Smooth(0, CliffWidth, deep), deep, bare, float.PositiveInfinity, float.NegativeInfinity);
    }

    // The start rim.
    private void Cliff(float x, float z, float height, float across, float deep, out RimColumn column)
    {
        float ground = height + _lift(x, z), up = Smooth(0, CliffWidth, deep);
        bool bare = deep < CliffWidth + 1.5f;
        float top = EdgeAt(x, z, ground + _depth(x, z), across) + Top(x, z, deep, ref bare), raised = float.Lerp(ground, top, up);
        // Nothing hangs over on the side of the middle lands, where it is hardly higher.
        float reach = across < 0 ? Overhang * Smooth(-0.3f, 0.35f, Noise(x, z, OverhangLength, 2, 864)) : 0;
        column = new RimColumn(raised, deep, bare, float.PositiveInfinity, float.NegativeInfinity);
        if (deep < reach && reach > LeastOverhang)
        {
            // Round, and lower where it ends to both sides.
            float back = deep / reach, high = (top - ground) * float.Lerp(LowHollow, HighHollow, Smooth(-0.3f, 0.3f, Noise(x, z, OverhangLength / 2, 1, 865))) * Smooth(0, 0.6f, reach / Overhang);
            float low = ground + high * MathF.Sqrt(1 - back * back) + 2 * Noise(x, z, 12, 1, 858);
            if (low > ground + LeastRoof) column = new RimColumn(ground, deep, true, low, top);
        }

        if (!_pieces.TryGetValue(Cell(x, z), out var near)) return;
        float nearest = 0, aside = 0, along = 0;
        Climb? climb = null;
        float half = CanyonHalf * (1 + 0.25f * Noise(x, z, 16, 1, 857));
        foreach (var piece in near)
        {
            float away = Distance(piece, x, z, out float t, out float side) - half;
            if (away < nearest) (nearest, aside, along, climb) = (away, side, float.Lerp(piece.AlongFrom, piece.AlongTo, t), piece.Climb);
        }
        if (climb == null) return;
        float level = aside > LedgeFrom && !climb.IsGap(along) ? float.Lerp(climb.Level(along), raised, climb.Out(along)) : climb.From;
        // Its mouth goes over into the ground in front of the rim.
        level = float.Lerp(MathF.Max(ground, 0), level, Smooth(0, 10, deep));
        column = new RimColumn(level, deep, true, float.PositiveInfinity, float.NegativeInfinity);
    }

    // How high the top of the start rim lies: even along its edge, and as high as the land behind it where that begins.
    private float EdgeAt(float x, float z, float ground, float across)
    {
        var at = new Vector2(Short(x - _line.Middle.X), Short(z - _line.Middle.Y));
        float direction = MathF.Atan2(at.Y, at.X) / MathF.Tau * _edge.Length, before = MathF.Floor(direction);
        float edge = float.Lerp(_edge[(int)before & _edge.Length - 1], _edge[(int)before + 1 & _edge.Length - 1], direction - before);
        float top = float.Lerp(edge, ground, Smooth(EdgeTo, LandFrom, across)) + Dam * (1 - Smooth(DamFull, DamFrom, _room(x, z)));
        return across < 0 ? MathF.Max(top, ground + LeastCliff) : top;
    }

    // Unevenness on the top of a rim, where the rock lies bare here and there.
    private float Top(float x, float z, float deep, ref bool bare)
    {
        float top = Smooth(40, 52, deep);
        if (top <= 0) return 0;
        bare |= Noise(x, z, 48, 2, 856) > 0.22f;
        return top * TopNoise * Noise(x, z, 72, 2, 855);
    }

    private (int, int) Cell(float x, float z)
    {
        float period = _grid.Period;
        int cells = (int)period >> CellBits;
        return ((int)MathF.Floor((x + period / 2) / (1 << CellBits)) & cells - 1, (int)MathF.Floor((z + period / 2) / (1 << CellBits)) & cells - 1);
    }

    private float Distance(in Piece piece, float x, float z, out float along, out float aside)
    {
        var at = new Vector2(x + 0.5f, z + 0.5f) - piece.From;
        at = new Vector2(Short(at.X), Short(at.Y));
        var way = piece.To - piece.From;
        along = Math.Clamp(Vector2.Dot(at, way) / MathF.Max(1e-6f, way.LengthSquared()), 0, 1);
        aside = (way.X * at.Y - way.Y * at.X) / MathF.Max(1e-3f, way.Length());
        return Vector2.Distance(at, way * along);
    }

    // ---- The ways ----

    // In blocks along the rim and across it, away from the start: into the rock, there and back behind two walls of it, and out on the top.
    private static readonly Vector2[] Canyon = [new(0, -Mouth), new(0, -62), new(6, -46), new(28, -40), new(140, -42), new(160, -24), new(140, -6), new(28, -6), new(8, 12), new(28, 30), new(110, 30)];

    private List<Way> Open(Func<float, float, float> height, Func<float, float, float> room)
    {
        var ways = new List<Way>();
        int directions = _line.Shape.Directions;
        // Should water or people leave no place, a way between them is better than none.
        foreach (float from in new[] { FromWater, FromWater / 3 })
        {
            int first = (int)(PlanetNoise.Random(0, 0, _seed + 860) * directions);
            // Jumps around the rim, as 97 and the number of directions share no factor.
            for (int i = 0; i < directions && ways.Count < WaysWanted; i++)
                Cut((first + i * 97 & directions - 1) * MathF.Tau / directions, PlanetNoise.Random(i, 1, _seed + 861) < 0.5f ? -1 : 1, from);
            if (ways.Count > 0) break;
        }
        return ways;

        void Cut(float angle, float side, float from)
        {
            var line = Course(angle, Canyon, side);
            var (inner, end) = (line[0], line[^1]);
            var behind = World(angle + side * Canyon[^1].X / _line.Radius(angle, out _), Mouth);
            if (ways.Any(w => Apart(w.Inner, inner) < WaysApart) || !line.Append(behind).All(at => room(at.X, at.Y) > from) || height(inner.X, inner.Y) <= 2) return;
            float length = Length(line) - Lead, low = height(inner.X, inner.Y) + _lift(inner.X, inner.Y);
            bool bare = false;
            float high = EdgeAt(end.X, end.Y, height(end.X, end.Y) + _lift(end.X, end.Y), _line.Across(end.X, end.Y)) + Top(end.X, end.Y, Half, ref bare);
            // The level parts beside the gaps leave less way to climb.
            if (high - low < LeastCliff || high - low > SteepestLedge * length * (1 - 2 * LevelAtGap / GapEvery)) return;
            Lay(line, new Climb(low, high, length));
            ways.Add(new Way(inner, behind));
        }

        float Apart(Vector2 a, Vector2 b) => new Vector2(Short(a.X - b.X), Short(a.Y - b.Y)).Length();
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
    private List<Vector2> Course(float angle, Vector2[] way, float side)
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
            var place = World(angle + side * at.X / radius, at.Y);
            return place + 3 * new Vector2(Noise(place.X, place.Y, 40, 1, 862), Noise(place.X, place.Y, 40, 1, 863));
        }
    }

    // Catmull-Rom, from b to c.
    private static Vector2 Bent(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t) =>
        b + t / 2 * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));

    private void Lay(List<Vector2> line, Climb climb)
    {
        float at = -Lead;
        for (int i = 1; i < line.Count; i++)
        {
            float next = at + Vector2.Distance(line[i - 1], line[i]);
            Keep(new Piece(climb, line[i - 1], line[i], at, next));
            at = next;
        }
    }

    private void Keep(Piece piece)
    {
        float reach = CanyonHalf * 1.3f + 1;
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
