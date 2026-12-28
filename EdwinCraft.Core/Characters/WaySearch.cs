using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Looks for the shortest way on foot between two places (A* over the blocks one can stand on). The search is spread
/// over ticks with <see cref="Advance"/>, so that a long one never holds up a frame, and gives up after
/// <see cref="MaxPlaces"/>. A step climbs one block at most and never leads into water or lava.
/// </summary>
public sealed class WaySearch
{
    /// <summary>Places looked at before a goal counts as out of reach; enough for a way through a whole village.</summary>
    public const int MaxPlaces = 4000;
    private const float DiagonalCost = 1.4142f, ClimbCost = 0.5f;
    private static readonly (int X, int Z)[] Sides = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    private readonly record struct Place(int X, int Y, int Z);

    private readonly Func<int, int, int, bool> _isSolid, _isFluid;
    private readonly float _halfWidth;
    private readonly int _maxDrop;
    private readonly Vector3 _to;
    private readonly Place _goal;
    private readonly PriorityQueue<Place, float> _open = new();
    private readonly Dictionary<Place, (Place From, float Cost)> _reached = [];
    private readonly HashSet<Place> _left = [];

    /// <summary>Whether the search is over.</summary>
    public bool Done { get; private set; }
    /// <summary>Points to walk to one after the other, the last one is the goal; null when there is no way (or none yet).</summary>
    public IReadOnlyList<Vector3>? Way { get; private set; }

    /// <param name="from">Feet at the start, and <paramref name="to"/> at the goal.</param>
    /// <param name="halfWidth">Half the width of the walker, for cutting corners.</param>
    /// <param name="maxDrop">Most blocks a step may go down. With 1 the way can also be walked back.</param>
    public WaySearch(Vector3 from, Vector3 to, Func<int, int, int, bool> isSolid, Func<int, int, int, bool> isFluid,
        float halfWidth = PhysicsSystem.PlayerBody.HalfWidth, int maxDrop = 1)
    {
        (_isSolid, _isFluid, _halfWidth, _maxDrop, _to) = (isSolid, isFluid, halfWidth, maxDrop, to);
        _goal = Standing(to);
        var start = Standing(from);
        _reached[start] = (start, 0);
        _open.Enqueue(start, Estimate(start));
    }

    // The cell of someone's feet. Feet on a slab are in the slab's own cell, which counts as ground here.
    private Place Standing(Vector3 feet)
    {
        var (x, y, z) = (Floor(feet.X), Floor(feet.Y + 0.01f), Floor(feet.Z));
        return new Place(x, _isSolid(x, y, z) ? y + 1 : y, z);
    }

    /// <summary>Looks at up to <paramref name="places"/> more places.</summary>
    public void Advance(int places)
    {
        for (; places > 0 && !Done; places--)
        {
            if (_left.Count >= MaxPlaces || !_open.TryDequeue(out var place, out _))
            {
                Done = true;
                return;
            }
            // Queued again when a shorter way to it was found.
            if (!_left.Add(place)) { places++; continue; }
            if (place == _goal)
            {
                Way = Straighten(place);
                Done = true;
                return;
            }
            Span<bool> level = stackalloc bool[4];
            for (int i = 0; i < 4; i++)
            {
                if (Step(place, Sides[i].X, Sides[i].Z) is not { } next) continue;
                level[i] = next.Y == place.Y;
                Reach(place, next, 1 + ClimbCost * Math.Abs(next.Y - place.Y));
            }
            // Diagonals only on level ground with room on both sides.
            for (int i = 0; i < 4; i++)
            {
                var (a, b) = (Sides[i], Sides[(i + 1) % 4]);
                if (level[i] && level[(i + 1) % 4] && Step(place, a.X + b.X, a.Z + b.Z) is { } next && next.Y == place.Y)
                    Reach(place, next, DiagonalCost);
            }
        }
    }

    private void Reach(Place from, Place next, float cost)
    {
        cost += _reached[from].Cost;
        if (_reached.TryGetValue(next, out var known) && known.Cost <= cost) return;
        _reached[next] = (from, cost);
        _open.Enqueue(next, cost + Estimate(next));
    }

    private float Estimate(Place place)
    {
        int x = Math.Abs(place.X - _goal.X), z = Math.Abs(place.Z - _goal.Z);
        return Math.Max(x, z) + (DiagonalCost - 1) * Math.Min(x, z) + ClimbCost * Math.Abs(place.Y - _goal.Y);
    }

    /// <summary>Where a step into a neighbouring column ends; null when it is blocked, too deep or wet.</summary>
    private Place? Step(Place from, int dx, int dz)
    {
        var (x, y, z) = (from.X + dx, from.Y, from.Z + dz);
        if (_isSolid(x, y + 1, z)) return null;
        if (_isSolid(x, y, z))
            return _isSolid(from.X, y + 2, from.Z) || _isSolid(x, y + 2, z) || _isFluid(x, y + 1, z) ? null : new Place(x, y + 1, z);
        for (int drop = 0; drop <= _maxDrop; drop++)
        {
            if (_isFluid(x, y - drop, z)) return null;
            if (_isSolid(x, y - drop - 1, z)) return new Place(x, y - drop, z);
        }
        return null;
    }

    // The points where the walker has to turn: whatever lies on a free, level straight line in between is left out.
    private List<Vector3> Straighten(Place goal)
    {
        var places = new List<Place>();
        for (var at = goal; ; at = _reached[at].From)
        {
            places.Add(at);
            if (_reached[at].From == at) break;
        }
        places.Reverse();
        var way = new List<Vector3>();
        for (int from = 0; from < places.Count - 1;)
        {
            int to = from + 1;
            while (to + 1 < places.Count && places[to + 1].Y == places[from].Y && IsFree(places[from], places[to + 1])) to++;
            way.Add(Centre(places[to]));
            from = to;
        }
        if (way.Count > 0) way.RemoveAt(way.Count - 1);
        way.Add(_to);
        return way;
    }

    private bool IsFree(Place from, Place to)
    {
        float dx = to.X - from.X, dz = to.Z - from.Z;
        int samples = (int)(MathF.Max(MathF.Abs(dx), MathF.Abs(dz)) * 4);
        for (int i = 1; i <= samples; i++)
        {
            float x = from.X + 0.5f + dx * i / samples, z = from.Z + 0.5f + dz * i / samples;
            for (int corner = 0; corner < 4; corner++)
            {
                int cx = Floor(x + (corner % 2 * 2 - 1) * _halfWidth), cz = Floor(z + (corner / 2 * 2 - 1) * _halfWidth);
                if (_isSolid(cx, from.Y, cz) || _isSolid(cx, from.Y + 1, cz) || _isFluid(cx, from.Y, cz) || !_isSolid(cx, from.Y - 1, cz)) return false;
            }
        }
        return true;
    }

    private static Vector3 Centre(Place place) => new(place.X + 0.5f, place.Y, place.Z + 0.5f);
    private static int Floor(float value) => (int)MathF.Floor(value);
}
