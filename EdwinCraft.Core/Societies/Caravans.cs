using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Societies;

/// <summary>A way along the roads, in blocks from its first end.</summary>
public sealed class Route
{
    private readonly IReadOnlyList<Vector2> _line;
    private readonly float[] _along;

    public Route(IReadOnlyList<Vector2> line)
    {
        (_line, _along) = (line, new float[line.Count]);
        for (int i = 1; i < line.Count; i++) _along[i] = _along[i - 1] + Vector2.Distance(line[i - 1], line[i]);
    }

    public float Length => _along[^1];

    /// <summary>The place so many blocks from the first end, and the direction the way has there.</summary>
    public (Vector2 Place, Vector2 Ahead) At(float along)
    {
        along = Math.Clamp(along, 0, Length);
        int next = Array.BinarySearch(_along, along);
        next = Math.Clamp(next < 0 ? ~next : next, 1, _along.Length - 1);
        var (from, to) = (_line[next - 1], _line[next]);
        float piece = _along[next] - _along[next - 1];
        return piece <= 0 ? (to, Vector2.UnitX) : (Vector2.Lerp(from, to, (along - _along[next - 1]) / piece), (to - from) / piece);
    }
}

/// <summary>A caravan on the road: its letter, and the way it goes.</summary>
/// <param name="Backwards">Whether it goes the route from its last end to its first.</param>
public readonly record struct Caravan(Letter Letter, Route Route, bool Backwards)
{
    /// <summary>Blocks it has behind it at a time, in rounds.</summary>
    public float Gone(double now) => Route.Length * (float)Math.Clamp((now - Letter.Left) / Letter.Travel, 0, 1);

    /// <summary>Blocks per second.</summary>
    public float Speed => Route.Length / (Letter.Travel * SocietyRounds.RoundSeconds);

    /// <summary>A place on its way, so many blocks from where it left, and where the way leads there.</summary>
    public (Vector2 Place, Vector2 Ahead) At(float gone)
    {
        var (place, ahead) = Route.At(Backwards ? Route.Length - gone : gone);
        return (place, Backwards ? -ahead : ahead);
    }
}

/// <summary>
/// Where the caravans are that the ledgers speak of. A letter only knows when it left and when it arrives; between the two
/// the caravan is on the road the same part of the way. Nothing here changes a ledger, and ways are only looked for near
/// someone who can see them.
/// </summary>
public sealed class Caravans(SocietyRounds rounds, PlanetAtlas atlas)
{
    // Roads wind, so they are a little longer than on the map.
    private const float Winding = 1.15f;

    private readonly IReadOnlyList<PlanetPlace> _places = SocietyFounding.Inhabited(atlas);
    private readonly RoadNet _roads = new(atlas);
    // By the two settlements, the lower number first; null where no road leads.
    private readonly Dictionary<(int, int), Route?> _routes = [];

    /// <summary>Those that are at most so many blocks from a place at a time, in rounds.</summary>
    public IEnumerable<Caravan> Near(Vector2 place, float within, double now)
    {
        foreach (var letter in rounds.UnderWay())
        {
            Settlement from = rounds.Settlements[letter.From], to = rounds.Settlements[letter.To];
            if (from.NeighbourAt(to.Index) is >= 0 and var there) { if (TooFar(from, there)) continue; }
            else if (to.NeighbourAt(from.Index) is >= 0 and var back) { if (TooFar(to, back)) continue; }
            else continue;
            if (RouteOf(from.Index, to.Index) is not { } route) continue;
            var caravan = new Caravan(letter, route, from.Index > to.Index);
            if (Way(place, caravan.At(caravan.Gone(now)).Place).Length() <= within) yield return caravan;
        }

        // From one end over here to the other is longer than the whole way: it cannot lead past.
        bool TooFar(Settlement end, int neighbour)
        {
            var other = rounds.Settlements[end.Neighbours[neighbour].To];
            float past = Way(place, new(end.X, end.Z)).Length() + Way(place, new(other.X, other.Z)).Length();
            return past > end.Neighbours[neighbour].Way * Winding + 2 * within;
        }
    }

    /// <summary>The road between two settlements, from the one with the lower number; null when there is none.</summary>
    public Route? RouteOf(int a, int b)
    {
        var ends = (Math.Min(a, b), Math.Max(a, b));
        if (_routes.TryGetValue(ends, out var known)) return known;
        return _routes[ends] = _roads.Line(_places[ends.Item1].Point, _places[ends.Item2].Point, SocietyFounding.LongestWay) is { Count: > 1 } line ? new Route(line) : null;
    }

    private static Vector2 Way(Vector2 from, Vector2 to)
    {
        var way = Directions.Way(new Vector3(from.X, 0, from.Y), new Vector3(to.X, 0, to.Y));
        return new(way.X, way.Z);
    }
}
