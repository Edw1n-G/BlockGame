using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>The sky over one place, each value 0..1.</summary>
/// <param name="Cover">The part of the sky behind clouds.</param>
/// <param name="Rain">How hard it rains or snows below them.</param>
/// <param name="Thunder">How much of that comes from a thunderstorm.</param>
public readonly record struct SkyOver(float Cover, float Rain, float Thunder);

/// <summary>Rain that will arrive at a place.</summary>
/// <param name="Seconds">Until then.</param>
/// <param name="From">The direction it comes from, along X and Z, of length 1.</param>
public readonly record struct Forecast(double Seconds, Vector2 From);

/// <summary>
/// The weather of a planet: fronts of clouds that drift with the wind of its climate, grow, rain and fade. They are fed by
/// the rain of the land below, so they die over deserts and keep raining over wet coasts. Everything follows from the
/// weather clock, so all players see the same sky, nothing is saved, and what comes can be told in advance.
/// Used by the main thread only.
/// </summary>
public sealed class PlanetWeather
{
    /// <summary>Points along one side of the map that <see cref="Paint"/> fills.</summary>
    public const int MapSize = 128;
    /// <summary>The fastest wind in the map, in blocks per second: a value of 1.</summary>
    public const float FastestWind = 8;
    /// <summary>The lower side of all clouds, and the upper side of the highest ones, in thunderstorms.</summary>
    public const float CloudBase = PlanetAtlas.CloudHeight, CloudTop = CloudBase + 110;

    /// <summary>Blocks from the lower to the upper side of the clouds, by the rain that falls from them.</summary>
    public static float ThicknessAt(float rain) => 26 + (CloudTop - CloudBase - 26) * rain;

    private const int Fronts = 90;
    private const float FrontSpeed = 4;
    /// <summary>How long a front lives, and how long it grows and fades.</summary>
    private const double Life = 2400, Growing = 300;
    private const double StepSeconds = 60;
    private const int Steps = (int)(Life / StepSeconds) + 1;
    // How much of the strength over a new piece of land a front takes on in one step: it lasts a few minutes over a desert.
    private const float Follow = 0.2f;
    private const float ThunderWarmth = 13, ThunderShare = 0.35f;

    /// <summary>One front from its birth to its end; its places are not wrapped, so that they can be joined by lines.</summary>
    private sealed record Track(long Number, Vector2[] Places, float[] Strength, float[] Warmth, float HalfWidth, float HalfLength, bool Thunders);

    /// <summary>A front at one moment. <paramref name="Along"/> is the way it moves.</summary>
    internal readonly record struct Front(int Index, long Number, Vector2 Place, Vector2 Along, float HalfWidth, float HalfLength, float Strength, float Thunder);

    private readonly PlanetAtlas _atlas;
    private readonly PlanetGrid _windGrid;
    private readonly float[] _windX, _windZ;
    private readonly float[] _clear = new float[MapSize * MapSize];
    private readonly byte[] _mapWindX = new byte[MapSize * MapSize], _mapWindZ = new byte[MapSize * MapSize];
    private readonly Track?[] _tracks = new Track?[Fronts];
    private readonly Front[] _fronts = new Front[Fronts];
    private double _frontsAt = double.NaN;

    public PlanetWeather(PlanetAtlas atlas)
    {
        _atlas = atlas;
        (_windGrid, _windX, _windZ) = new Climate(atlas.Seed).WindOver(atlas);
        for (int i = 0; i < _clear.Length; i++)
        {
            var place = PlaceOf(i % MapSize, i / MapSize);
            var wind = WindAt(place.X, place.Y);
            _clear[i] = ClearCover(place.X, place.Y);
            (_mapWindX[i], _mapWindZ[i]) = (Small(wind.X / FastestWind * 0.5f + 0.5f), Small(wind.Y / FastestWind * 0.5f + 0.5f));
        }
    }

    /// <summary>Blocks around the planet.</summary>
    public float Period => _atlas.Grid.Period;

    /// <summary>How the clouds move over a place, in blocks per second along X and Z.</summary>
    public Vector2 WindAt(float x, float z)
    {
        var wind = new Vector2(_windGrid.Sample(_windX, x, z), _windGrid.Sample(_windZ, x, z));
        float strength = wind.Length();
        if (strength < 1e-4f) return new Vector2(FrontSpeed * 0.4f, 0);
        // Between two belts the wind is weak, but a front must not stand still for its whole life.
        return wind / strength * FrontSpeed * Math.Clamp(strength, 0.4f, 1.5f);
    }

    // The few clouds of good weather: almost none over a desert.
    private float ClearCover(float x, float z) => 0.12f + 0.33f * MathF.Min(1, _atlas.Rain(x, z));

    /// <summary>The sky over a place.</summary>
    public SkyOver At(float x, float z, double seconds)
    {
        float cover = ClearCover(x, z), rain = 0, thunder = 0;
        foreach (var front in FrontsAt(seconds))
        {
            float here = Here(front, x, z);
            if (here <= 0) continue;
            cover = MathF.Max(cover, CoverOf(here));
            float falls = RainOf(here);
            rain = MathF.Max(rain, falls);
            thunder = MathF.Max(thunder, falls * front.Thunder);
        }
        return new(cover, rain, thunder);
    }

    /// <summary>How hard it rains or snows at a place; nothing falls above the clouds.</summary>
    public float RainAt(Vector3 place, double seconds) =>
        place.Y >= CloudTop ? 0 : At(place.X, place.Z, seconds).Rain * Math.Clamp((CloudTop - place.Y) / (CloudTop - CloudBase), 0, 1);

    /// <summary>The next rain at a place that is dry now; null when none comes within <paramref name="within"/> seconds.</summary>
    public Forecast? Next(float x, float z, double seconds, double within)
    {
        const double step = 30;
        const float some = 0.25f;
        if (At(x, z, seconds).Rain >= some) return null;
        for (double later = step; later <= within; later += step)
            foreach (var front in FrontsAt(seconds + later))
            {
                if (RainOf(Here(front, x, z)) < some) continue;
                // One that is born meanwhile cannot be seen yet.
                if (front.Number != NumberAt(front.Index, seconds)) return null;
                var way = Short(FrontsAt(seconds)[front.Index].Place - new Vector2(x, z));
                return new(later, way.LengthSquared() < 1 ? -front.Along : Vector2.Normalize(way));
            }
        return null;
    }

    /// <summary>
    /// The last lightning of the thunderstorm nearest to a place; null when none is near enough to be seen. It strikes
    /// somewhere below the storm, however far that is.
    /// </summary>
    public LightningStrike? LastStrike(float x, float z, double seconds, float within)
    {
        long slot = (long)Math.Floor(seconds / Storm.SlotSeconds);
        return StrikeIn(slot, x, z, within) is { } now && now.Time <= seconds ? now : StrikeIn(slot - 1, x, z, within);
    }

    private LightningStrike? StrikeIn(long slot, float x, float z, float within)
    {
        if (slot < 0) return null;
        // From the middle of its slot, so that everyone near a storm agrees on the front it belongs to.
        LightningStrike? nearest = null;
        foreach (var front in FrontsAt((slot + 0.5) * Storm.SlotSeconds))
        {
            if (front.Thunder * RainOf(front.Strength) < Storm.MinRain) continue;
            float part = MathF.Sqrt(Random(slot, front.Index, 1)) * 0.45f;
            var (sin, cos) = MathF.SinCos(Random(slot, front.Index, 2) * MathF.Tau);
            var across = new Vector2(-front.Along.Y, front.Along.X);
            var way = Short(front.Place + front.Along * (sin * part * front.HalfWidth) + across * (cos * part * front.HalfLength) - new Vector2(x, z));
            float distance = way.Length();
            if (distance > within || nearest is { } other && other.Distance <= distance) continue;
            nearest = new(slot * Fronts + front.Index, Storm.TimeIn(slot), MathF.Atan2(way.X, way.Y), distance);
        }
        return nearest;
    }

    /// <summary>
    /// Fills a map of the whole planet for the graphics card, <see cref="MapSize"/> points each way from its north-western
    /// corner: cloud cover, rain and the wind along X and Z in one byte each, first to last.
    /// </summary>
    public void Paint(double seconds, Span<uint> map)
    {
        Span<float> cover = new float[_clear.Length], rain = new float[_clear.Length];
        _clear.CopyTo(cover);
        float spacing = Period / MapSize;
        foreach (var front in FrontsAt(seconds))
        {
            int reach = (int)(MathF.Max(front.HalfLength, front.HalfWidth) / spacing) + 1;
            int column = (int)MathF.Floor((front.Place.X + Period / 2) / spacing), row = (int)MathF.Floor((front.Place.Y + Period / 2) / spacing);
            for (int r = row - reach; r <= row + reach; r++)
            for (int c = column - reach; c <= column + reach; c++)
            {
                var place = PlaceOf(c, r);
                float here = Here(front, place.X, place.Y);
                if (here <= 0) continue;
                int point = (r & (MapSize - 1)) * MapSize + (c & (MapSize - 1));
                cover[point] = MathF.Max(cover[point], CoverOf(here));
                rain[point] = MathF.Max(rain[point], RainOf(here));
            }
        }
        for (int i = 0; i < map.Length; i++)
            map[i] = Small(cover[i]) | (uint)Small(rain[i]) << 8 | (uint)_mapWindX[i] << 16 | (uint)_mapWindZ[i] << 24;
    }

    /// <summary>Fills a map of the ground, laid out like that of <see cref="Paint"/>: 0..510 blocks above the sea.</summary>
    public void PaintGround(Span<byte> map)
    {
        for (int i = 0; i < map.Length; i++)
        {
            var place = PlaceOf(i % MapSize, i / MapSize);
            map[i] = (byte)Math.Clamp(_atlas.Height(place.X, place.Y) / 2, 0, 255);
        }
    }

    private Vector2 PlaceOf(int column, int row) => (new Vector2(column, row) + new Vector2(0.5f)) * (Period / MapSize) - new Vector2(Period / 2);

    private static byte Small(float value) => (byte)Math.Clamp(MathF.Round(value * 255), 0, 255);

    private static float CoverOf(float here) => Smooth(0, 0.4f, here);
    private static float RainOf(float here) => Smooth(0.3f, 0.65f, here);

    private static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // The strength of a front at a place: an oval, wide across its way, strongest in the middle.
    private float Here(in Front front, float x, float z)
    {
        var way = Short(new Vector2(x, z) - front.Place);
        float along = Vector2.Dot(way, front.Along) / front.HalfWidth, across = (way.X * front.Along.Y - way.Y * front.Along.X) / front.HalfLength;
        return front.Strength * (1 - along * along - across * across);
    }

    // The short way around the planet.
    private Vector2 Short(Vector2 way) => new(way.X - Period * MathF.Round(way.X / Period), way.Y - Period * MathF.Round(way.Y / Period));

    internal ReadOnlySpan<Front> FrontsAt(double seconds)
    {
        if (seconds == _frontsAt) return _fronts;
        for (int i = 0; i < Fronts; i++)
        {
            long number = NumberAt(i, seconds);
            var track = _tracks[i];
            if (track?.Number != number) _tracks[i] = track = TrackOf(i, number);
            double age = seconds + Offset(i) - number * Life;
            float step = (float)(age / StepSeconds);
            int at = Math.Clamp((int)step, 0, Steps - 2);
            float part = Math.Clamp(step - at, 0, 1);
            var way = track.Places[at + 1] - track.Places[at];
            // Turned step by step, else the whole front would jerk round where its way bends.
            var next = at + 2 < Steps ? track.Places[at + 2] - track.Places[at + 1] : way;
            float strength = float.Lerp(track.Strength[at], track.Strength[at + 1], part) * Smooth(0, 1, (float)(Math.Min(age, Life - age) / Growing));
            float warmth = float.Lerp(track.Warmth[at], track.Warmth[at + 1], part);
            _fronts[i] = new(i, number, track.Places[at] + way * part, Vector2.Normalize(Vector2.Lerp(way, next, part) + new Vector2(1e-5f)),
                track.HalfWidth, track.HalfLength, strength, track.Thunders ? Smooth(ThunderWarmth - 3, ThunderWarmth + 3, warmth) : 0);
        }
        _frontsAt = seconds;
        return _fronts;
    }

    // The fronts begin one after the other, so that the sky never changes everywhere at once.
    private static double Offset(int index) => Life * index / Fronts;
    private static long NumberAt(int index, double seconds) => (long)Math.Floor((seconds + Offset(index)) / Life);

    private Track TrackOf(int index, long number)
    {
        // Of three places the one with the most rain: more fronts are born where the climate is wet.
        var place = Vector2.Zero;
        float most = -1;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var maybe = (new Vector2(Random(number, index, 10 + 2 * attempt), Random(number, index, 11 + 2 * attempt)) - new Vector2(0.5f)) * Period;
            float rain = _atlas.Rain(maybe.X, maybe.Y);
            if (rain > most) (place, most) = (maybe, rain);
        }
        var places = new Vector2[Steps];
        float[] strength = new float[Steps], warmth = new float[Steps];
        for (int step = 0; step < Steps; step++)
        {
            float x = place.X - Period * MathF.Round(place.X / Period), z = place.Y - Period * MathF.Round(place.Y / Period);
            float feeds = Smooth(0.1f, 0.9f, _atlas.Rain(x, z));
            places[step] = place;
            strength[step] = step == 0 ? feeds : strength[step - 1] + (feeds - strength[step - 1]) * Follow;
            warmth[step] = _atlas.Temperature(x, z);
            place += WindAt(x, z) * (float)StepSeconds;
        }
        return new(number, places, strength, warmth, 330 + 300 * Random(number, index, 1), 520 + 580 * Random(number, index, 2),
            Random(number, index, 3) < ThunderShare);
    }

    private float Random(long number, int index, int purpose) => PlanetNoise.Random((int)number, index, _atlas.Seed + 900 + purpose);
}
