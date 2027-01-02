using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>A tower of rock.</summary>
/// <param name="Foot">How far plateaus lift the ground it stands on.</param>
/// <param name="Height">Counts from that ground.</param>
internal readonly record struct Needle(float X, float Z, float Radius, float Height, float Foot)
{
    /// <summary>The scree around it ends here.</summary>
    public float Reach => Radius * 2.2f;
}

/// <summary>An arch of rock between two needles. <paramref name="Level"/> is the height of its deck, without the lift of the middle lands.</summary>
internal readonly record struct Arch(Vector2 From, Vector2 To, float Level, float Half);

/// <summary>What the relief makes of a column.</summary>
/// <param name="Height">The ground.</param>
/// <param name="Rock">How much the world graph may shape the rock here, 0..1.</param>
/// <param name="Bare">Whether the rock lies bare: cliffs, needles, and where an arch hangs above.</param>
/// <param name="Low">The lower side of the arch or bridge of rock above, with <paramref name="High"/> as its upper one; below it where there is none.</param>
/// <param name="Deep">How far the column lies inside a rim; at most 0 outside.</param>
/// <param name="Gate">How far it belongs to the way down through a gate, below which rivers vanish, 0..1.</param>
internal readonly record struct ReliefColumn(float Height, float Rock, bool Bare, float Low, float High, float Deep = 0, float Gate = 0)
{
    public bool HasArch => Low < High;
}

/// <summary>
/// Shapes the land between the mountains, which erosion leaves almost flat: plateaus in up to three tiers with cliffs and
/// ramps, gorges through them with bridges of rock, and groups of needles with arches. All of it keeps away from water,
/// roads and settlements, so those lie in valleys between the plateaus.
/// Most is decided once on a grid of the planet, as contours whose distance a column can work out, so that a cliff is as
/// steep wherever it stands. Nothing is random per column, so all levels of detail agree. Thread safe.
/// </summary>
internal sealed class PlanetRelief
{
    // Fine enough for the shortest wave of the contours.
    private const int GridSize = 512;
    /// <summary>Blocks from water, roads and villages up to which nothing is shaped, and from which on everything may be.</summary>
    private const float KeptFree = 40, AllFree = 160;
    // On some coasts plateaus come up to the sea and end there as cliffs.
    private const int CoastLength = 1400;
    /// <summary>A needle with its scree stands at least this far from them.</summary>
    private const float NeedleRoom = 80;
    /// <summary>Steeper land is left to the mountains.</summary>
    private const float GentleSlope = 0.16f, MountainSlope = 0.36f;

    private const int ContourLength = 520, RegionLength = 2300, RampLength = 210, GorgeLength = 1000;
    // Where the tiers begin in the field, and how high each is.
    private static readonly float[] TierFrom = [0, 0.22f, 0.42f];
    private static readonly float[] TierHeight = [27, 23, 21];
    /// <summary>Blocks from the foot of a cliff to its edge, and of a ramp to its top.</summary>
    private const float CliffWidth = 6, RampWidth = 58;
    // How far the noises can move a cliff, and how wide a ledge can be.
    private const float Ragged = 6, MostLedge = 7.5f;
    // Where contours lie far apart, distances along the field mean nothing.
    private const float LeastChange = 0.0012f;

    private const int HillLength = 260;
    private const float HillHeight = 26;

    /// <summary>No gorge is wider to either side of its middle.</summary>
    private const float GorgeReach = 30;
    private const float GorgeHalf = 5.5f, GorgeWall = 7, GorgeDepth = 17, GorgeFloor = 6;
    /// <summary>One bridge of rock may cross the gorges in each cell of so many blocks.</summary>
    private const int BridgeCell = 384;
    private const float BridgeHalf = 3.6f;

    /// <summary>So many blocks above its lower end, and below its upper one, the way through a gate goes over into the land around.</summary>
    private const float GateEdge = 20;

    private const int NeedleCell = 640, CellBits = 7, Cell = 1 << CellBits;
    private const float NeedleChance = 0.5f;

    private readonly PlanetAtlas _atlas;
    private readonly PlanetGrid _grid;
    private readonly int _period;
    // Values of about -2..2 as parts of this.
    private const float Unit = 16000;
    private readonly short[] _tiers, _gorges, _hills;
    // How deep the gorges are, as parts of 255.
    private readonly byte[] _depth;
    // What happens in the square between a point and the next ones. Most squares have little, and need no further look.
    private readonly byte[] _touched;
    private const byte Raised = 1, Hilly = 2, Cut = 4, Rimmed = 8, Coastal = 16;
    private readonly PlanetRim[] _rims;
    // How hard a land is to cross: 0 in the start land, PerZone in the middle lands, twice that in the far ones.
    private readonly byte[] _hard;
    private const byte PerZone = 100;
    private readonly Dictionary<(int X, int Z), List<int>> _needleCells = [], _archCells = [];

    public PlanetRelief(PlanetAtlas atlas)
    {
        _atlas = atlas;
        _period = atlas.Grid.Period;
        _grid = new PlanetGrid(GridSize, _period);
        var around = Room(atlas, _ => 0);
        var room = Room(atlas, p => atlas.IsBroad(p) && atlas.Grid.Block(p) is var (x, z) ? AllFree * Smooth(-0.02f, 0.12f, Noise(x, z, CoastLength, 2, 808)) : 0);
        _rims = [.. new[] { atlas.StartRim, atlas.FarRim }.OfType<RimLine>().Select(line => new PlanetRim(atlas.Grid, atlas.Seed, line, atlas.WaterDepth, atlas.Unlifted, atlas.LiftAt, (x, z) => _grid.Sample(around, x, z)))];
        _hard = new byte[_grid.Count];
        _grid.ForEach(p =>
        {
            var (x, z) = _grid.Block(p);
            _hard[p] = (byte)(atlas.StartRim?.Across(x, z) < 0 ? 0 : atlas.FarRim?.Across(x, z) > 0 ? 2 * PerZone : PerZone);
            if (_rims.Length == 0) return;
            // A plateau at the foot of a rim would be half the way up.
            room[p] = MathF.Min(room[p], _rims.Min(rim => MathF.Abs(rim.Line.Across(x, z))) - RimLine.Half);
        });
        (_tiers, _gorges, _hills) = (new short[_grid.Count], new short[_grid.Count], new short[_grid.Count]);
        (_depth, _touched) = (new byte[_grid.Count], new byte[_grid.Count]);
        var slope = new float[atlas.Grid.Count];
        atlas.Grid.ForEach(p => slope[p] = atlas.SlopeAt(p));
        _grid.ForEach(p =>
        {
            var (blockX, blockZ) = _grid.Block(p);
            float x = blockX, z = blockZ;
            float hard = _hard[p] / (float)PerZone, wild = MathF.Max(0, hard - 1);
            // In the far lands the plateaus come closer and leave narrow valleys.
            float free = Smooth(KeptFree + 10 * wild, AllFree - 65 * wild, room[p]) * (1 - Smooth(GentleSlope, MountainSlope, atlas.Grid.Sample(slope, x, z)));
            float region = Noise(x, z, RegionLength, 2, 801);
            float tiers = Noise(x, z, ContourLength, 4, 802, 0.42f) + 0.5f * region + (hard < 1 ? -0.1f : 0.2f) + 0.35f * wild - 1.6f * (1 - free);
            _tiers[p] = Kept(tiers);
            _gorges[p] = Kept(Noise(x, z, GorgeLength, 3, 803, 0.4f));
            _depth[p] = (byte)(255 * MathF.Min(1, hard) * free * Smooth(-0.2f, 0.05f, Noise(x, z, RegionLength, 2, 804) + 0.5f * region));
            _hills[p] = Kept(free * Smooth(-0.35f, 0.25f, Noise(x, z, RegionLength / 2, 1, 840)) * MathF.Max(0, 0.45f + 0.75f * Noise(x, z, HillLength, 2, 841, 0.35f)));
        });
        // Where water lies in the square or beside it.
        _grid.ForEach(p => _touched[p] = Touched(p, around[p] < 3 * _grid.Spacing));
        (Needles, Arches) = Stand(room, around, slope);
        // The graph shapes the rock by up to 20 blocks, and hills may lie below.
        _highestNeedle = Needles.Count == 0 ? 0 : Needles.Max(n => MathF.Max(0, atlas.Unlifted(n.X, n.Z)) + atlas.LiftAt(n.X, n.Z) + n.Foot + n.Height) + 50;
        for (int i = 0; i < Needles.Count; i++)
        {
            var needle = Needles[i];
            Remember(_needleCells, i, needle.X - needle.Reach, needle.Z - needle.Reach, needle.X + needle.Reach, needle.Z + needle.Reach);
        }
        for (int i = 0; i < Arches.Count; i++)
        {
            var (from, to, _, half) = Arches[i];
            Vector2 low = Vector2.Min(from, to) - new Vector2(half + 4), high = Vector2.Max(from, to) + new Vector2(half + 4);
            Remember(_archCells, i, low.X, low.Y, high.X, high.Y);
        }

        static short Kept(float value) => (short)(Math.Clamp(value, -2, 2) * Unit);
    }

    /// <summary>The closed cliffs around the start land and around the middle lands.</summary>
    public IReadOnlyList<PlanetRim> Rims => _rims;
    public IReadOnlyList<Needle> Needles { get; }
    public IReadOnlyList<Arch> Arches { get; }

    // Between points the fields lie between the values of the 16 around, and change no faster than these do.
    private byte Touched(int point, bool coastal)
    {
        int highest = int.MinValue, hills = 0, depth = 0, nearest = int.MaxValue, change = 0;
        bool above = false, below = false;
        for (int row = -1; row <= 2; row++)
        for (int column = -1; column <= 2; column++)
        {
            int at = _grid.Offset(point, column, row), gorge = _gorges[at];
            highest = Math.Max(highest, _tiers[at]);
            hills = Math.Max(hills, _hills[at]);
            if (row is 0 or 1 && column is 0 or 1) depth |= _depth[at];
            (above, below, nearest) = (above | gorge > 0, below | gorge <= 0, Math.Min(nearest, Math.Abs(gorge)));
            if (column < 2) change = Math.Max(change, Math.Abs(gorge - _gorges[_grid.Offset(at, 1, 0)]));
            if (row < 2) change = Math.Max(change, Math.Abs(gorge - _gorges[_grid.Offset(at, 0, 1)]));
        }
        float fastest = MathF.Max(1.42f * change / _grid.Spacing, LeastChange * Unit);
        bool cut = depth != 0 && (above && below || nearest <= GorgeReach * fastest);
        return (byte)((highest > 0 ? Raised : 0) | (hills > 0 ? Hilly : 0) | (cut ? Cut : 0) | (_rims.Any(IsNear) ? Rimmed : 0) | (coastal ? Coastal : 0));

        // The square reaches from the point to the next ones.
        bool IsNear(PlanetRim rim) => _grid.Block(point) is var (x, z) && MathF.Abs(rim.Line.Across(x, z)) < RimLine.Half + 20 + 3 * _grid.Spacing;
    }

    // Blocks to the next water, road or settlement, for each point of the grid, and how many more water leaves.
    private float[] Room(PlanetAtlas atlas, Func<int, float> atWater)
    {
        var grid = _grid;
        var room = new float[grid.Count];
        Array.Fill(room, float.MaxValue);
        int Here(int p) => atlas.Grid.Block(p) is var (x, z) ? grid.PointAt(x, z) : 0;
        for (int p = 0; p < atlas.Grid.Count; p++) if (atlas.IsSea(p) || atlas.IsLake(p) || atlas.IsRiver(p)) room[Here(p)] = MathF.Min(room[Here(p)], atlas.IsRiver(p) ? 0 : atWater(p));
        foreach (var road in atlas.Roads) foreach (int p in road.Points) room[Here(p)] = MathF.Min(room[Here(p)], 10);
        // Less than nothing where a place needs more room than its point.
        foreach (var place in atlas.Places)
            room[Here(place.Point)] = MathF.Min(room[Here(place.Point)], place.Kind switch
            {
                PlaceKind.City => -260, PlaceKind.Town => -150, PlaceKind.Village => -80, PlaceKind.Outpost => -40,
                // The islands hang at a height that knows the map alone, and the halls below have their mouths around them.
                PlaceKind.FloatingIslands => -260, _ => float.MaxValue
            });
        // Twice there and back, as the way may lead over the border.
        for (int round = 0; round < 2; round++)
        {
            for (int p = 0; p < room.Length; p++) Near(p);
            for (int p = room.Length - 1; p >= 0; p--) Near(p);
        }
        return room;

        void Near(int p)
        {
            float least = room[p];
            for (int d = 0; d < 8; d++) least = MathF.Min(least, room[grid.Next(p, d)] + grid.Step(d));
            room[p] = least;
        }
    }

    // Groups of needles, each group with at most two arches between neighbours.
    private (List<Needle>, List<Arch>) Stand(float[] room, float[] water, float[] slope)
    {
        var needles = new List<Needle>();
        var arches = new List<Arch>();
        int cells = _period / NeedleCell;
        float size = _period / (float)cells;
        for (int cellZ = 0; cellZ < cells; cellZ++)
        for (int cellX = 0; cellX < cells; cellX++)
        {
            int salt = 0, number = cellZ * cells + cellX;
            float Roll() => PlanetNoise.Random(number, salt++, _atlas.Seed + 810);
            if (Roll() >= NeedleChance) continue;
            // So far inside that a group never meets that of the next cell.
            float x = (cellX + 0.3f + 0.4f * Roll()) * size - _period / 2f, z = (cellZ + 0.3f + 0.4f * Roll()) * size - _period / 2f;
            var (sin, cos) = MathF.SinCos(Roll() * MathF.Tau);
            int wanted = 3 + (int)(5 * Roll()), first = needles.Count;
            float tallest = 60 + 75 * Roll();
            for (int i = 0; i < wanted; i++)
            {
                // Along a line, as if a wall of rock had fallen apart.
                float along = (i - (wanted - 1) / 2f) * 42 + 16 * (Roll() - 0.5f), aside = 46 * (Roll() - 0.5f);
                float radius = 9 + 13 * Roll(), height = tallest * (0.55f + 0.45f * Roll());
                float nx = x + cos * along - sin * aside, nz = z + sin * along + cos * aside;
                if (_grid.Sample(room, nx, nz) < NeedleRoom || _grid.Sample(water, nx, nz) < NeedleRoom || _atlas.Grid.Sample(slope, nx, nz) > MountainSlope) continue;
                needles.Add(new Needle(nx, nz, radius, height, Land(nx, nz, out _, out _, out _)));
            }
            int built = 0;
            for (int i = first + 1; i < needles.Count && built < 2; i++)
            {
                var (a, b) = (needles[i - 1], needles[i]);
                Vector2 from = new(a.X, a.Z), to = new(b.X, b.Z);
                float gap = Vector2.Distance(from, to) - a.Radius - b.Radius, lower = MathF.Min(a.Height, b.Height);
                if (gap is < 8 or > 40 || lower < 45) continue;
                // Both ends must meet rock, so the lower needle decides.
                float level = MathF.Min(Ground(a), Ground(b)) + lower * (0.5f + 0.15f * Roll());
                arches.Add(new Arch(from, to, level, 3.2f + 2.5f * Roll()));
                built++;
            }
        }
        foreach (var rim in _rims)
            foreach (var way in rim.Ways)
            {
                Mark(way.Inner, rim.Line.Middle);
                Mark(way.Outer, rim.Line.Middle);
            }
        return (needles, arches);

        // Two needles and an arch stand in front of every hidden way, so that one who looks around finds it.
        void Mark(Vector2 mouth, Vector2 start)
        {
            var at = mouth;
            // Away from the rock, whichever side it is on.
            for (int i = 0; i < 24 && _rims.Min(rim => MathF.Abs(rim.Line.Across(at.X, at.Y))) < RimLine.Half + 42; i++)
                at = mouth + (i + 1) * 4 * Vector2.Normalize(mouth - Nearest(mouth, start));
            var aside = mouth == at ? Vector2.UnitX : Vector2.Normalize(at - mouth);
            aside = new Vector2(-aside.Y, aside.X) * 20;
            Needle one = Tower(at - aside, 46), other = Tower(at + aside, 38);
            if (_grid.Sample(water, at.X, at.Y) < 34) return;
            needles.Add(one);
            needles.Add(other);
            arches.Add(new Arch(new(one.X, one.Z), new(other.X, other.Z), MathF.Min(Ground(one), Ground(other)) + 21, 3.5f));
        }

        Needle Tower(Vector2 at, float height) => new(at.X, at.Y, 7, height, 0);

        // A place on the line of the rim beside a mouth: towards the start from the outer side, away from it from the inner one.
        Vector2 Nearest(Vector2 mouth, Vector2 start)
        {
            var way = new Vector2(Short(mouth.X - start.X), Short(mouth.Y - start.Y));
            float side = _rims[0].Line.Across(mouth.X, mouth.Y) < 0 ? 1 : -1;
            return mouth + side * Vector2.Normalize(way);
        }

        float Ground(Needle needle) => MathF.Max(0, _atlas.Unlifted(needle.X, needle.Z)) + needle.Foot;
    }

    private void Remember(Dictionary<(int, int), List<int>> cells, int number, float lowX, float lowZ, float highX, float highZ)
    {
        for (int x = Down(lowX); x <= Down(highX); x++)
        for (int z = Down(lowZ); z <= Down(highZ); z++)
        {
            var cell = (Down(Canonical(x * Cell)), Down(Canonical(z * Cell)));
            if (!cells.TryGetValue(cell, out var list)) cells[cell] = list = [];
            list.Add(number);
        }
    }

    private static int Down(float block) => (int)MathF.Floor(block) >> CellBits;
    private float Canonical(float block) => block - _period * MathF.Floor((block + _period / 2f) / _period);
    private float Short(float way) => way - _period * MathF.Round(way / _period);

    private static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private float Noise(float x, float z, int length, int layers, int salt, float gain = 0.5f) =>
        PlanetNoise.Fractal((x + _period / 2f) / _period, (z + _period / 2f) / _period, _period / length, layers, _atlas.Seed + salt, gain);

    /// <summary>Shapes a column whose ground lies at <paramref name="height"/> without the relief and without the lift of the middle lands. The result has both.</summary>
    public ReliefColumn At(float x, float z, float height)
    {
        // Under the sea there is nothing but the rims.
        var column = height > 0 ? At(x, z, height, TouchedAt(x, z)) : new ReliefColumn(height, 0, false, float.PositiveInfinity, float.NegativeInfinity);
        if (InRim(x, z, column.Height, out var rim)) return new ReliefColumn(rim.Height, 0, rim.Bare, rim.Low, rim.High, rim.Deep);
        if (_atlas.LiftAt(x, z) is not (not 0 and var lift)) return column;
        return column with { Height = column.Height + lift, Low = column.Low + lift, High = column.High + lift, Gate = Math.Clamp(MathF.Min(lift, PlanetAtlas.MiddleLift - lift) / GateEdge, 0, 1) };
    }

    private bool InRim(float x, float z, float height, out RimColumn column)
    {
        if ((TouchedAt(x, z) & Rimmed) != 0)
            foreach (var rim in _rims)
                if (rim.Shape(x, z, height, out column)) return true;
        column = default;
        return false;
    }

    /// <summary>Whether a column belongs to a closed rim, from its top down to the bottom of the world.</summary>
    public bool IsRim(float x, float z) => InRim(x, z, 0, out _);

    /// <summary>Whether a square of columns may touch a rim.</summary>
    public bool MayBeRim(int startX, int startZ, int size)
    {
        if (_rims.Length == 0) return false;
        float half = size / 2f, reach = RimLine.Half + 20 + size;
        return _rims.Any(rim => MathF.Abs(rim.Line.Across(startX + half, startZ + half)) < reach);
    }

    private byte TouchedAt(float x, float z) => _touched[_grid.At((int)MathF.Floor((x + _period / 2f) / _grid.Spacing - 0.5f), (int)MathF.Floor((z + _period / 2f) / _grid.Spacing - 0.5f))];

    private ReliefColumn At(float x, float z, float height, byte touched)
    {
        bool bare = false;
        float cliff = 0, tiers = 0, lift = (touched & Raised) != 0 ? Land(x, z, out cliff, out tiers, out bare) : 0, rock = cliff;
        float low = float.PositiveInfinity, high = float.NegativeInfinity;

        // Rolling hills, so that the land between is no table; flat-topped plateaus have lower ones.
        float hills = (touched & Hilly) != 0 ? HillHeight * Between(_hills, x, z, out _) : 0;
        lift += hills * (1 - 0.6f * MathF.Min(1, lift / TierHeight[0]));

        float open = (touched & Cut) != 0 ? Depth(x, z) : 0;
        if (open > 0)
        {
            float cut = Gorge(x, z, tiers) * Smooth(0, 0.5f, open);
            if (cut > 0)
            {
                float top = height + lift, floor = MathF.Max(height - GorgeDepth * open, MathF.Min(height, GorgeFloor));
                lift = float.Lerp(lift, floor - height, cut);
                if (top - floor > 8)
                {
                    bare |= cut < 0.92f;
                    // The graph would close a gorge that narrow.
                    rock *= 1 - cut;
                    if (top - floor > 20 && open > 0.6f && Bridge(x, z) is var side && side < BridgeHalf)
                    {
                        high = top - 0.6f * MathF.Max(0, side - 2);
                        low = top - 4 - 9 * (1 - cut) * (1 - cut) - 1.5f * Noise(x, z, 12, 1, 822);
                        bare = true;
                    }
                }
            }
        }

        if (lift != 0 && (touched & Coastal) != 0)
        {
            // Only down to the water, where a cliff then stands.
            float dry = Smooth(0.9f, 0.1f, _atlas.WaterDepth(x, z));
            bare = dry > 0 && (bare || dry < 1 && MathF.Abs(lift) > 6);
            (lift, rock) = (lift * dry, rock * dry);
        }

        if (_needleCells.TryGetValue((Down(Canonical(x)), Down(Canonical(z))), out var near))
        {
            float ragged = 1 + 0.2f * Noise(x, z, 32, 2, 830), around = lift;
            foreach (int i in near)
            {
                var needle = Needles[i];
                float dx = Short(x - needle.X), dz = Short(z - needle.Z);
                float away = MathF.Sqrt(dx * dx + dz * dz) / (needle.Radius * ragged);
                if (away >= 1.6f) continue;
                // Scree, a shoulder, and the tower itself.
                float risen = needle.Height * (0.1f * Smooth(1.6f, 1, away) + 0.5f * Smooth(1.02f, 0.84f, away) + 0.4f * Smooth(0.76f, 0.6f, away));
                // On the edge of a cliff or gorge it stands on its own foot, or it would be cut in two.
                lift = MathF.Max(lift, float.Lerp(around, needle.Foot, Smooth(1.05f, 0.85f, away)) + risen);
                if (away >= 1.1f) continue;
                rock = MathF.Max(rock, Smooth(1.1f, 0.95f, away) * Smooth(0.35f, 0.6f, away));
                // Grass keeps to the top.
                bare |= away > 0.48f;
            }
        }
        if (_archCells.TryGetValue((Down(Canonical(x)), Down(Canonical(z))), out near))
            foreach (int i in near)
            {
                var arch = Arches[i];
                Vector2 way = arch.To - arch.From, at = new(Short(x - arch.From.X), Short(z - arch.From.Y));
                float along = Math.Clamp(Vector2.Dot(at, way) / way.LengthSquared(), 0, 1), aside = Vector2.Distance(at, way * along);
                float half = arch.Half * (1 + 0.25f * Noise(x, z, 16, 1, 831));
                if (aside >= half) continue;
                // Thin in the middle, and round at its sides.
                float end = MathF.Abs(2 * along - 1), edge = aside / half;
                high = arch.Level + 3 * (1 - end * end) - 1.5f * edge * edge;
                low = arch.Level - 3 - 15 * end * end + 2 * edge * edge;
                bare = true;
            }
        return new ReliefColumn(height + lift, Math.Clamp(rock, 0, 1), bare, low, high);
    }

    /// <summary>Whether rock lies bare at a column, where nothing grows.</summary>
    public bool IsBare(float x, float z)
    {
        // Asked for every column that is seen, and most have none of it. Hills alone bare nothing, but a gorge through them is deeper.
        byte touched = TouchedAt(x, z);
        if ((touched & Rimmed) != 0 && InRim(x, z, _atlas.Unlifted(x, z), out var rim)) return rim.Bare;
        if ((touched & ~Coastal) is Hilly or Rimmed or 0) touched = 0;
        var cell = (Down(Canonical(x)), Down(Canonical(z)));
        if (touched == 0 && !_needleCells.ContainsKey(cell) && !_archCells.ContainsKey(cell)) return false;
        return At(x, z, MathF.Max(0, _atlas.Unlifted(x, z)), touched).Bare;
    }

    // How far the plateaus lift a column. Cliff is 1 in the middle of a cliff and 0 beside it; field is the value the tiers come from;
    // bare are the cliffs with a rim of rock, as a thick layer of earth would show at their edges.
    private float Land(float x, float z, out float cliff, out float field, out bool bare)
    {
        float lift = Tiers(x, z, out cliff, out field, out bare);
        // Higher walls in the far lands.
        return lift <= 0 ? lift : lift * (1 + 0.3f * GloomAt(x, z));
    }

    /// <summary>How far a place belongs to the far, dark lands, 0..1.</summary>
    public float GloomAt(float x, float z) => MathF.Max(0, Sample(_hard, x, z) / PerZone - 1);

    private float Tiers(float x, float z, out float cliff, out float field, out bool bare)
    {
        cliff = 0;
        bare = false;
        field = Between(_tiers, x, z, out float change);
        if (field <= 0) return 0;
        change = MathF.Max(change, LeastChange);
        // Most land lies far from every edge, and needs none of the noises.
        if (IsFarFromEdges(field, change, RampWidth + Ragged, out float whole)) return whole;
        float ramp = Smooth(0.16f, 0.36f, Noise(x, z, RampLength, 1, 805));
        if (ramp <= 0 && IsFarFromEdges(field, change, CliffWidth + Ragged + MostLedge, out whole)) return whole;
        // Buttresses and gullies along the cliffs, none on the ramps.
        float ragged = (1 - ramp) * (4.5f * Noise(x, z, 32, 2, 806) + 1);
        float width = float.Lerp(CliffWidth, RampWidth, ramp), lift = 0;
        for (int tier = 0; tier < TierFrom.Length; tier++)
        {
            float inside = (field - TierFrom[tier]) / change + ragged;
            if (inside <= 0) continue;
            // A ledge halfway up, here wide and there gone.
            float ledge = (1 - ramp) * 7 * MathF.Max(0, Noise(x, z, 96, 1, 807 + tier));
            float risen = ramp > 0.5f || ledge < 1.5f ? Smooth(0, width, inside)
                : 0.55f * Smooth(0, width * 0.6f, inside) + 0.45f * Smooth(width * 0.6f + ledge, width + ledge, inside);
            lift += TierHeight[tier] * risen;
            cliff = MathF.Max(cliff, (1 - ramp) * 4 * risen * (1 - risen));
            bool onLedge = ledge > 4 && inside > width * 0.6f + 1 && inside < width * 0.6f + ledge - 1;
            bare |= ramp < 0.6f && !onLedge && inside < width + (ledge < 1.5f ? 0 : ledge) + 1.5f;
        }
        return lift;
    }

    // Whether no tier begins or ends within so many blocks; then also what the tiers below lift.
    private static bool IsFarFromEdges(float field, float change, float reach, out float lift)
    {
        lift = 0;
        for (int tier = 0; tier < TierFrom.Length; tier++)
        {
            float inside = field - TierFrom[tier];
            if (inside >= reach * change) lift += TierHeight[tier];
            else if (inside > -reach * change) return false;
        }
        return true;
    }

    // 1 in a gorge, 0 outside, and in between on its walls. Higher land has wider ones.
    private float Gorge(float x, float z, float tiers)
    {
        float middle = Between(_gorges, x, z, out float change);
        float away = MathF.Abs(middle) / MathF.Max(change, LeastChange);
        if (away > GorgeReach) return 0;
        float half = GorgeHalf * (1 + 0.6f * Noise(x, z, 128, 1, 820)) + 2 * Noise(x, z, 24, 1, 821), wall = tiers > 0.2f ? GorgeWall * 1.4f : GorgeWall;
        return 1 - Smooth(half, half + wall, away);
    }

    private float Depth(float x, float z) => Sample(_depth, x, z) / 255;

    private float Sample(byte[] values, float x, float z)
    {
        float column = (x + _period / 2f) / _grid.Spacing - 0.5f, row = (z + _period / 2f) / _grid.Spacing - 0.5f;
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        float right = column - left, down = row - top;
        int a = values[_grid.At(left, top)], b = values[_grid.At(left + 1, top)], c = values[_grid.At(left, top + 1)], d = values[_grid.At(left + 1, top + 1)];
        return (a | b | c | d) == 0 ? 0 : float.Lerp(float.Lerp(a, b, right), float.Lerp(c, d, right), down);
    }

    // Blocks beside the line on which a bridge may lie: one straight line per cell, along either axis.
    private float Bridge(float x, float z)
    {
        // Cells that fit around the planet.
        int cells = _period / BridgeCell;
        float size = _period / (float)cells;
        int cellX = (int)MathF.Floor((Canonical(x) + _period / 2f) / size), cellZ = (int)MathF.Floor((Canonical(z) + _period / 2f) / size);
        float line = (0.2f + 0.6f * PlanetNoise.Random(cellX, cellZ, _atlas.Seed + 823)) * size;
        bool alongX = PlanetNoise.Random(cellX, cellZ, _atlas.Seed + 824) < 0.5f;
        float at = alongX ? Canonical(z) + _period / 2f - cellZ * size : Canonical(x) + _period / 2f - cellX * size;
        return MathF.Abs(at - line);
    }

    // A field between its points, without edges (a cubic B-spline), and how much it changes per block.
    private float Between(short[] field, float x, float z, out float change)
    {
        float column = (x + _period / 2f) / _grid.Spacing - 0.5f, row = (z + _period / 2f) / _grid.Spacing - 0.5f;
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        Vector4 across = PlanetGround.Weights(column - left), down = PlanetGround.Weights(row - top);
        Vector4 acrossSlope = PlanetGround.Slopes(column - left), downSlope = PlanetGround.Slopes(row - top);
        float value = 0, alongX = 0, alongZ = 0;
        for (int j = 0; j < 4; j++)
        {
            var four = new Vector4(field[_grid.At(left - 1, top + j - 1)], field[_grid.At(left, top + j - 1)], field[_grid.At(left + 1, top + j - 1)], field[_grid.At(left + 2, top + j - 1)]);
            float here = Vector4.Dot(four, across);
            value += down[j] * here;
            alongX += down[j] * Vector4.Dot(four, acrossSlope);
            alongZ += downSlope[j] * here;
        }
        change = MathF.Sqrt(alongX * alongX + alongZ * alongZ) / (_grid.Spacing * Unit);
        return value / Unit;
    }

    /// <summary>Whether a needle or arch may reach into a cube of blocks, where coarse samples could miss it.</summary>
    public bool MayStandIn(int startX, int startY, int startZ, int size)
    {
        // None stands on a mountain.
        if (startY > _highestNeedle || startY + size < 0) return false;
        float half = size / 2f;
        foreach (var needle in Needles)
            if (MathF.Abs(Short(needle.X - startX - half)) <= needle.Reach + half && MathF.Abs(Short(needle.Z - startZ - half)) <= needle.Reach + half) return true;
        return false;
    }

    // Kept so that chunks far above need not look.
    private readonly float _highestNeedle;
}
