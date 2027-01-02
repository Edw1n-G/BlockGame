using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>The cave around the listener, as far as <see cref="CaveScares"/> asks about it. Unloaded cells are neither floor nor lit.</summary>
public interface ICaveSpace
{
    /// <summary>Whether something could stand in a cell: room for two blocks above loaded, dry ground.</summary>
    bool CanStand(int x, int y, int z);
    /// <summary>Whether a cell stops sight and sound.</summary>
    bool IsWall(int x, int y, int z);
    /// <summary>Whether a light burns close to a cell.</summary>
    bool IsLit(int x, int y, int z);
}

/// <summary>
/// Frightening noises in caves, minutes apart: something runs through the dark, pebbles come loose, claws scrape, something
/// breathes. They come from places that are really there: cells one can walk to from the listener, but which the listener
/// cannot see, because they lie around a corner or too far off in the dark. Nothing is there to be seen. Pure logic (no audio).
/// </summary>
public sealed class CaveScares
{
    public const string Run = "cave_run", Pebbles = "cave_pebbles", Claws = "cave_claws", Breath = "cave_breath";

    /// <summary>How far away a noise may be, in blocks along each axis.</summary>
    public const int Reach = 26;
    /// <summary>From here on the dark hides what no wall hides; a lantern in the hand lights less far.</summary>
    public const float SightInTheDark = 14;
    /// <summary>Nothing is heard closer than this.</summary>
    public const float Nearest = 6;
    /// <summary>Footfalls of one run.</summary>
    public const int MinSteps = 7, MaxSteps = 20;
    public const float MinPause = 75, MaxPause = 210;

    // Looking through more cells would be felt as a hitch, and this is a hall of 50 blocks across.
    private const int MaxCells = 2000;
    // Where the cave has no hidden place, it is looked through again when the listener has gone on a bit.
    private const float RetrySeconds = 8;
    // A footfall per block every 0.12 seconds is the pace of the bat take the steps are cut from.
    private const float MinStepSeconds = 0.11f, MaxStepSeconds = 0.14f;
    // Above the ground, so that the line to the ear does not run through the floor.
    private const float Height = 0.5f;

    private static readonly (int X, int Z)[] Sides = [(1, 0), (0, 1), (-1, 0), (0, -1)];
    private static readonly string[] Single = [Pebbles, Claws, Breath];

    private readonly Random _random;
    private readonly Queue<Vector3> _steps = new();
    private float _untilStep, _stepSeconds, _untilNext;
    private string? _lastSingle;

    public CaveScares(int? seed = null)
    {
        _random = seed is { } s ? new Random(s) : new Random();
        _untilNext = Between(MinPause / 2, MaxPause / 2);
    }

    /// <summary>
    /// Lets time pass and reports what is heard as (sound name, place). The pause only runs down in caves, and a run
    /// breaks off when the listener leaves the cave.
    /// </summary>
    public void Update(float seconds, bool inCave, Vector3 ear, ICaveSpace space, Action<string, Vector3> play)
    {
        if (!inCave) { _steps.Clear(); return; }
        if (_steps.Count > 0)
        {
            _untilStep -= seconds;
            // At most one per update: after a hitch the steps must not fall together.
            if (_untilStep > 0) return;
            play(Run, _steps.Dequeue());
            _untilStep = _stepSeconds * Between(0.9f, 1.1f);
            return;
        }
        if ((_untilNext -= seconds) > 0) return;
        _untilNext = TryStart(ear, space, play) ? Between(MinPause, MaxPause) : RetrySeconds;
    }

    private bool TryStart(Vector3 ear, ICaveSpace space, Action<string, Vector3> play)
    {
        var cells = Walkable(ear, space);
        // Half of all scares are runs, and a cave too small for one has the others.
        if (_random.Next(2) == 0 && FindRun(cells, ear, space) is { } way)
        {
            foreach (var place in way) _steps.Enqueue(place);
            _stepSeconds = Between(MinStepSeconds, MaxStepSeconds);
            _untilStep = 0;
            return true;
        }
        for (int attempt = 0; attempt < 12 && cells.Count > 0; attempt++)
        {
            var place = Middle(cells[_random.Next(cells.Count)].Cell);
            if (!IsHidden(place, ear, space)) continue;
            string sound;
            do sound = Single[_random.Next(Single.Length)]; while (sound == _lastSingle);
            play(_lastSingle = sound, place);
            return true;
        }
        return false;
    }

    /// <summary>A stretch of a way through the cave, all of it hidden: towards the listener or away.</summary>
    private List<Vector3>? FindRun(List<((int X, int Y, int Z) Cell, int From)> cells, Vector3 ear, ICaveSpace space)
    {
        for (int attempt = 0; attempt < 6 && cells.Count > 0; attempt++)
        {
            // The far end is among the cells reached last; from there the way leads back to the listener.
            var way = new List<Vector3>();
            for (int at = _random.Next(cells.Count / 2, cells.Count); at >= 0; at = cells[at].From)
            {
                var place = Middle(cells[at].Cell);
                if (IsHidden(place, ear, space)) way.Add(place);
                else if (way.Count >= MinSteps) break;
                else way.Clear();
            }
            if (way.Count < MinSteps) continue;
            // The end next to the listener is the one that counts.
            int steps = Math.Min(way.Count, _random.Next(MinSteps, MaxSteps + 1));
            way.RemoveRange(0, way.Count - steps);
            if (_random.Next(2) == 0) way.Reverse();
            return way;
        }
        return null;
    }

    /// <summary>The cells one can walk to from below the listener, nearest first, each with the index of the one before it.</summary>
    private static List<((int X, int Y, int Z) Cell, int From)> Walkable(Vector3 ear, ICaveSpace space)
    {
        var cells = new List<((int X, int Y, int Z) Cell, int From)>();
        int x = (int)MathF.Floor(ear.X), y = (int)MathF.Floor(ear.Y), z = (int)MathF.Floor(ear.Z);
        int floor = y;
        while (floor > y - 8 && !space.CanStand(x, floor, z)) floor--;
        if (floor == y - 8) return cells;
        var seen = new HashSet<(int, int, int)> { (x, floor, z) };
        cells.Add(((x, floor, z), -1));
        for (int i = 0; i < cells.Count && cells.Count < MaxCells; i++)
        {
            var (cx, cy, cz) = cells[i].Cell;
            foreach (var (sx, sz) in Sides)
            for (int step = 1; step >= -2; step--)
            {
                var next = (X: cx + sx, Y: cy + step, Z: cz + sz);
                if (Math.Abs(next.X - x) > Reach || Math.Abs(next.Z - z) > Reach || Math.Abs(next.Y - y) > Reach) continue;
                if (!space.CanStand(next.X, next.Y, next.Z)) continue;
                if (seen.Add(next)) cells.Add((next, i));
                break;
            }
        }
        return cells;
    }

    private static bool IsHidden(Vector3 place, Vector3 ear, ICaveSpace space)
    {
        float distance = Vector3.Distance(place, ear);
        if (distance < Nearest) return false;
        if (IsBehindWall(place, ear, space)) return true;
        return distance >= SightInTheDark && !space.IsLit((int)MathF.Floor(place.X), (int)MathF.Floor(place.Y), (int)MathF.Floor(place.Z));
    }

    /// <summary>Whether a wall stands between a place and the ear; such a sound arrives dull, and mostly as echo.</summary>
    public static bool IsBehindWall(Vector3 place, Vector3 ear, ICaveSpace space)
    {
        var way = place - ear;
        // Half-block steps may slip past the edge of a block, which nobody hears.
        int steps = (int)(way.Length() * 2);
        for (int i = 1; i < steps; i++)
        {
            var p = ear + way * i / steps;
            if (space.IsWall((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z))) return true;
        }
        return false;
    }

    private static Vector3 Middle((int X, int Y, int Z) cell) => new(cell.X + 0.5f, cell.Y + Height, cell.Z + 0.5f);

    private float Between(float min, float max) => min + (max - min) * (float)_random.NextDouble();
}
