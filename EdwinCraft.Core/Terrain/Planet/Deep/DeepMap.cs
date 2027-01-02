using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Planet.Deep;

/// <summary>A column of the deep world.</summary>
/// <param name="Edge">Blocks to the wall around it; below 0 there is only closed rock.</param>
/// <param name="Water">Up to where water stands.</param>
/// <param name="Falls">Whether water falls from the ceiling here.</param>
internal readonly record struct DeepColumn(float Edge, float Floor, float Ceiling, int Water, bool Falls)
{
    public bool IsOpen => Edge > 0 && Ceiling > Floor;
}

/// <summary>A column of the hall of the boss sea.</summary>
/// <param name="Side">How far out it lies: 0 in the middle, 1 at the wall.</param>
internal readonly record struct SeaColumn(float Side, float Floor, float Ceiling, bool Falls);

/// <summary>
/// The shape of the world far below the planet: one wide hollow under closed rock, with hills, lakes, and rivers that
/// begin where water falls from the ceiling, and above it a hall with a sea below the far rim. In the middle of that sea an
/// island holds the stairs down, behind a single gate. Follows from the atlas and its seed alone. Thread safe.
/// </summary>
internal sealed class DeepMap
{
    /// <summary>Nobody gets through the rock between these heights but by the ways that are made for it.</summary>
    public const int Plate = PlanetGround.Mantle, PlateBottom = Plate - 32;
    /// <summary>Nobody digs deeper.</summary>
    public const int Bottom = -832;
    /// <summary>The surface of the lakes that lie lowest.</summary>
    public const int Lakes = -712;
    /// <summary>About half the width of the hollow, and how far it may reach at most.</summary>
    public const float Radius = 2000, Widest = 2450;
    /// <summary>The surface of the boss sea; one stands on its shore and its island two blocks above it.</summary>
    public const int SeaLevel = -240, Shore = SeaLevel + 2;
    /// <summary>The hall of the sea lies between these heights, its closed walls included.</summary>
    public const int SeaBottom = -330, SeaTop = -140;
    /// <summary>About half the width of the hall, and how far its closed walls reach at most.</summary>
    public const float SeaRadius = 150, SeaWidest = 175;
    /// <summary>From the middle of the sea to the shore where one comes in.</summary>
    public const float ShoreAt = 126;

    // The stairs wind around the middle of the island.
    private const float StairRadius = 20, StairHalf = 2.2f, StairClimb = 0.5f;
    private const int StairHeight = 5;
    /// <summary>The floor at the foot of the stairs.</summary>
    public const int Foot = -690;
    /// <summary>Everything so near to the stairs is closed rock on the way down to the deep.</summary>
    public const float Core = 38;
    private const float Pillar = 46, Mound = 34;
    /// <summary>A planet must be so far around for a deep world.</summary>
    private const int LeastPeriod = 12000;
    private const float FromGates = 500;

    private readonly PlanetAtlas _atlas;
    private readonly int _seed;
    private readonly Lazy<DeepRivers> _rivers;

    internal int Seed => _seed;

    /// <summary>The middle of the hollow, and of the boss sea.</summary>
    public Vector2 Middle { get; }
    public Vector2 Sea { get; }
    /// <summary>Away from the start, from the shore of the sea towards its island.</summary>
    public Vector2 Outwards { get; }

    /// <summary>The gate on the island: whoever closes it closes the way down. Its middle on the ground, the way through it, its width and height.</summary>
    public (Vector3 Middle, Vector2 Through, int Width, int Height) Gate => (new Vector3(Sea.X, Shore, Sea.Y) - 31 * new Vector3(Outwards.X, 0, Outwards.Y), Outwards, 5, StairHeight);

    private DeepMap(PlanetAtlas atlas, Vector2 sea, Vector2 outwards)
    {
        (_atlas, _seed, Sea, Outwards) = (atlas, atlas.Seed ^ 0x6DEE, sea, outwards);
        Middle = sea + 1000 * outwards;
        _rivers = new(() => new DeepRivers(this, _seed));
    }

    /// <summary>Null on a planet that is too small or has no far lands.</summary>
    public static DeepMap? Of(PlanetAtlas atlas)
    {
        if (atlas.FarRim is not { } rim || atlas.Grid.Period < LeastPeriod) return null;
        const int directions = 256;
        int first = (int)(PlanetNoise.Random(1, 2, atlas.Seed ^ 0x6DEE) * directions);
        (float Worth, Vector2 At, Vector2 Outwards) best = (float.MinValue, default, default);
        for (int i = 0; i < directions; i++)
        {
            float angle = (first + i) * MathF.Tau / directions, radius = rim.Radius(angle, out float change);
            var (sin, cos) = MathF.SinCos(angle);
            var outwards = Vector2.Normalize(new Vector2(cos, sin) - change / radius * new Vector2(-sin, cos));
            var at = rim.Middle + radius * new Vector2(cos, sin);
            // The way down begins on land in the middle lands, and that into the far end of the deep in the far ones.
            float worth = MathF.Min(rim.FromGate(at.X, at.Y), FromGates) / FromGates;
            for (int away = 1; away <= 5; away++) if (atlas.Height(at.X - 100 * away * outwards.X, at.Y - 100 * away * outwards.Y) > 84) worth += 0.4f;
            for (int away = 1; away <= 15; away++) if (atlas.Height(at.X + 200 * away * outwards.X, at.Y + 200 * away * outwards.Y) > 3) worth += 0.1f;
            // The way down has no room below a floating island.
            var descent = at - (SeaWidest + 60) * outwards;
            if (atlas.Islands.Middles.Any(m => new Vector2(atlas.Islands.Short(m.X - descent.X), atlas.Islands.Short(m.Z - descent.Y)).Length() < 300)) worth -= 2;
            if (worth > best.Worth + 0.01f) best = (worth, at, outwards);
        }
        return new DeepMap(atlas, best.At, best.Outwards);
    }

    /// <summary>The short way from a place to a block, whose coordinates may be those beyond the border of the map.</summary>
    public Vector2 From(Vector2 place, float x, float z) => new(_atlas.Islands.Short(x - place.X), _atlas.Islands.Short(z - place.Y));

    /// <summary>Whether the hollow or its walls may reach into a box of blocks, seen from above.</summary>
    public bool MayBeDeep(int startX, int startZ, int size) => Meets(Middle, Widest, startX, startZ, size);
    /// <summary>The same for the hall of the sea and the stairs.</summary>
    public bool MayBeSea(int startX, int startZ, int size) => Meets(Sea, SeaWidest, startX, startZ, size);

    private bool Meets(Vector2 middle, float reach, int startX, int startZ, int size)
    {
        float half = size / 2f;
        var way = Vector2.Abs(From(middle, startX + half, startZ + half));
        return way.X < reach + half && way.Y < reach + half;
    }

    // ---- The deep ----

    internal float Noise(Vector2 at, int length, int layers, int salt)
    {
        // By the place in the hollow, so the border of the map does not matter.
        const int around = 16384;
        return PlanetNoise.Fractal(at.X / around + 0.5f, at.Y / around + 0.5f, around / length, layers, _seed + salt);
    }

    /// <summary>Blocks from a place to the wall, roughly; below 0 outside.</summary>
    internal float EdgeAt(Vector2 at) => Radius * (1 + 0.12f * Noise(at, 1024, 2, 1)) + 40 * Noise(at, 128, 2, 2) - at.Length();

    /// <summary>The ground without water, and the ceiling. Places count from the <see cref="Middle"/>.</summary>
    internal (float Edge, float Floor, float Ceiling) Natural(Vector2 at)
    {
        float edge = EdgeAt(at);
        if (edge <= 0) return (edge, 0, 0);
        float floor = -698 + 78 * Noise(at, 1024, 2, 3) + 30 * Noise(at, 256, 3, 4);
        float ceiling = -490 + 48 * Noise(at, 512, 3, 5) + 6 * Noise(at, 32, 2, 6);
        // Pillars that carry the ceiling.
        float pillar = Noise(at, 512, 2, 7) - 0.42f;
        if (pillar > -0.16f)
        {
            float part = Math.Clamp((pillar + 0.16f) / 0.16f, 0, 1);
            part = 130 * part * part * part;
            (floor, ceiling) = (floor + part, ceiling - part);
        }
        // Rock that hangs down.
        if (Noise(at, 48, 1, 8) - 0.45f is var hanging and > 0) ceiling -= hanging * 190;
        // The rock around the stairs, with level ground at its foot.
        float fromStairs = Vector2.Distance(at, Sea - Middle);
        if (fromStairs < 150)
        {
            floor = float.Lerp(floor, Foot, Ease((150 - fromStairs) / 70));
            if (fromStairs < Pillar + 30)
            {
                float close = 1 - Math.Clamp((fromStairs - Pillar) / 30, 0, 1);
                close = close * close * close;
                (floor, ceiling) = (floor + 130 * close, float.Lerp(ceiling, -570, close));
            }
        }
        // Floor and ceiling meet at the wall.
        float open = 1 - Math.Clamp(edge / 260, 0, 1);
        open = 1 - open * open * open;
        return (edge, float.Lerp(-606, floor, open), MathF.Min(float.Lerp(-604, ceiling, open), PlateBottom - 20));
    }

    /// <summary>What is known about a column, whose coordinates may reach over the border of the map.</summary>
    public DeepColumn At(float x, float z)
    {
        var at = From(Middle, x, z);
        var (edge, floor, ceiling) = Natural(at);
        if (edge <= 0) return new DeepColumn(edge, 0, 0, PlanetWater.None, false);
        int water = _rivers.Value.Shape(at, ref floor, out bool falls);
        if (water == PlanetWater.None && floor < Lakes) water = Lakes;
        return new DeepColumn(edge, floor, ceiling, water, falls);
    }

    /// <summary>Where water falls from the ceiling: the places on the map and the height of the pool below.</summary>
    public IEnumerable<(Vector2 At, int Level)> Falls => _rivers.Value.Falls.Select(f => (Middle + f.At, f.Level));

    private static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // ---- The boss sea ----

    /// <summary>A column of the hall, by its way from the middle of the <see cref="Sea"/>.</summary>
    public SeaColumn SeaAt(Vector2 at)
    {
        float away = at.Length(), side = away / (SeaRadius * (1 + 0.05f * Noise(at, 128, 2, 20)));
        float floor = -296 + 10 * Noise(at, 48, 2, 21), ceiling = -166 + 9 * Noise(at, 64, 2, 22) - 26 * side * side;
        if (Noise(at, 24, 1, 23) - 0.4f is var hanging and > 0) ceiling -= 60 * hanging;
        // The walls.
        float wall = Math.Clamp((side - 0.86f) / 0.14f, 0, 1);
        floor = float.Lerp(floor, -204, wall * wall);
        ceiling = float.Lerp(ceiling, -206, wall * wall * wall);
        // The shore where one comes in, and the island. Nothing joins them but the water.
        float fromShore = Vector2.Distance(at, -ShoreAt * Outwards);
        if (side < 1) floor = MathF.Max(floor, Shore - 0.9f * MathF.Max(0, fromShore - 24));
        if (away < Mound) floor = Shore - 1 + 17 * MathF.Sqrt(1 - away * away / (Mound * Mound));
        floor = MathF.Max(floor, Shore - 1.3f * MathF.Max(0, away - 45));
        bool falls = false;
        for (int i = 0; i < 3; i++)
        {
            // Away from the shore, where the sea gets its water from.
            float angle = MathF.Atan2(Outwards.Y, Outwards.X) + (i - 1) * 1.25f + 0.5f * (PlanetNoise.Random(i, 5, _seed) - 0.5f);
            falls |= IsIn(at - 104 * new Vector2(MathF.Cos(angle), MathF.Sin(angle)), 3.2f + 2 * PlanetNoise.Random(i, 6, _seed));
        }
        return new SeaColumn(side, floor, ceiling, falls);
    }

    /// <summary>How far a place lies in the open of the deep world or the hall of the sea, 0..1: there its mushrooms and crystals give a faint light everywhere.</summary>
    public float OpenAt(Vector3 place)
    {
        if (place.Y >= SeaTop) return 0;
        var fromSea = From(Sea, place.X, place.Z);
        float away = fromSea.Length();
        if (place.Y > SeaBottom) return Ease((SeaRadius + 4 - away) / 16) * Ease((place.Y - SeaLevel + 70) / 30);
        // Not on the stairs, nor in the caves beside the hollow.
        return Ease((PlateBottom - place.Y) / 16) * Ease(EdgeAt(From(Middle, place.X, place.Z)) / 60) * Ease((away - StairRadius - 8) / 24);
    }

    /// <summary>Whether a place lies in the hollow or the hall, in the air or in water.</summary>
    public bool IsOpen(float x, float y, float z)
    {
        if (y < PlateBottom) return At(x, z) is { IsOpen: true } column && y > column.Floor && y < column.Ceiling;
        return From(Sea, x, z) is var at && at.Length() < SeaWidest && SeaAt(at) is var hall && hall.Side < 1 && y > hall.Floor && y < hall.Ceiling;
    }

    /// <summary>Whether a column belongs to falling water: a ragged circle.</summary>
    internal bool IsIn(Vector2 from, float radius) => from.LengthSquared() is var far && far < (radius + 2) * (radius + 2) && MathF.Sqrt(far) < radius + 2.5f * Noise(from + new Vector2(3000), 6, 1, 30);

    /// <summary>What the stairs make of a block near them: open, a light in the wall, or what was there.</summary>
    public enum Stair : byte { None, Open, Light }

    /// <param name="at">The way from the middle of the <see cref="Sea"/>.</param>
    public Stair StairAt(Vector2 at, int y)
    {
        if (y is < Foot or >= Shore + StairHeight) return Stair.None;
        var inwards = -Outwards;
        // Through the gate to the first step.
        if (y >= Shore) { if (IsTunnel(inwards, 52)) return Stair.Open; }
        const float turn = StairRadius * StairClimb, all = (Shore - Foot) / turn;
        // And at the foot out into the deep.
        if (y < Foot + StairHeight)
        {
            float last = MathF.Atan2(inwards.Y, inwards.X) + all;
            if (IsTunnel(new Vector2(MathF.Cos(last), MathF.Sin(last)), 120)) return Stair.Open;
        }
        float away = at.Length();
        if (away < StairRadius - StairHalf || away > StairRadius + StairHalf + 1) return Stair.None;
        float angle = MathF.Atan2(at.Y, at.X) - MathF.Atan2(inwards.Y, inwards.X);
        angle -= MathF.Floor(angle / MathF.Tau) * MathF.Tau;
        // The turn whose steps lie right below.
        float round = MathF.Floor((Shore - y - turn * angle) / (turn * MathF.Tau));
        for (float k = round; k <= round + 1; k++)
        {
            float done = angle + k * MathF.Tau;
            if (done < 0 || done > all) continue;
            int step = (int)MathF.Floor(Shore - turn * done);
            if (y < step || y >= step + StairHeight) continue;
            if (away < StairRadius + StairHalf) return Stair.Open;
            return y == step + 2 && done % 0.7f < 1.1f / StairRadius ? Stair.Light : Stair.None;
        }
        return Stair.None;

        bool IsTunnel(Vector2 way, float length)
        {
            float along = Vector2.Dot(at, way);
            return along > StairRadius - StairHalf && along < length && MathF.Abs(Vector2.Dot(at, new Vector2(-way.Y, way.X))) < 2.5f;
        }
    }
}
