using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Terrain.Labyrinths;

/// <summary>
/// Where the labyrinths of a planet lie: shortcuts below its rims and dungeons at every stage of the way, all found
/// at once when a chunk first asks. A pure function of the planet, the seed and the files, so a server and its clients
/// agree without loading anything. Only full-resolution chunks show them. Thread safe.
/// </summary>
public sealed class LabyrinthPlacement
{
    /// <summary>So far from the line of a rim its cliffs have surely ended.</summary>
    private const float OutsideRim = RimLine.Half + 20;
    /// <summary>Climb of a way per block, which one walks up without jumping much.</summary>
    private const float Climb = 0.5f;
    private const float WayStep = 1.5f;
    /// <summary>A way leads so far from its room before it winds, and stays level in a small hall every so many points.</summary>
    private const float Lead = 27;
    private const int HallEvery = 70, HallLength = 8;
    /// <summary>Blocks between two labyrinths, between two shortcuts below a rim, and from a mouth to the hidden ways over it.</summary>
    private const float Apart = 320, ShortcutsApart = 1300, FromHiddenWays = 130;
    /// <summary>The first dungeon of the start land lies at most so far from where players start, and no nearer than the other.</summary>
    private const float NearStart = 750, NearestStart = 180;
    private const int TriesPerPlace = 70, Turns = 8;
    private static readonly float[] Windings = [17, 23, 30];

    private readonly TerrainGenerator terrain;
    private readonly PlanetAtlas planet;
    private readonly LabyrinthBlocks blocks;
    private readonly WaySurvey survey;
    private readonly Lazy<LabyrinthSite[]> _sites;

    internal LabyrinthPlacement(TerrainGenerator terrain, PlanetAtlas planet, IReadOnlyList<Labyrinth> kinds, LabyrinthBlocks blocks)
    {
        (this.terrain, this.planet, this.blocks, survey) = (terrain, planet, blocks, new WaySurvey(terrain));
        _sites = new(() => FindAll(kinds));
    }

    /// <summary>All labyrinths of the planet.</summary>
    public IReadOnlyList<LabyrinthSite> Sites => _sites.Value;

    /// <summary>Digs the part of the labyrinths that lies in a full-resolution chunk; makes the blocks when it was all air.</summary>
    public void Place(ChunkCoord coord, ref ushort[]? chunk)
    {
        foreach (var site in _sites.Value)
        {
            var (x, z) = Near(site, coord.X * 16, coord.Z * 16);
            if (site.Meets(x, coord.Y * 16, z, x + 15, coord.Y * 16 + 15, z + 15)) site.Place(ref chunk, x, coord.Y * 16, z, blocks);
        }
    }

    /// <summary>Whether a plant whose base is at this block (canonical coordinates) would stand in or over a mouth.</summary>
    public bool Blocks(int x, int y, int z, int distance)
    {
        foreach (var site in _sites.Value)
        {
            var (nx, nz) = Near(site, x, z);
            if (site.Meets(nx - distance, y, nz - distance, nx + distance, y, nz + distance) && site.IsAtMouth(nx, y, nz, distance)) return true;
        }
        return false;
    }

    /// <summary>What an untouched chest at this block (canonical coordinates) holds; null when none of a labyrinth stands there.</summary>
    public IReadOnlyList<(ushort Block, int Count)>? LootAt(int x, int y, int z)
    {
        foreach (var site in _sites.Value)
            if (Near(site, x, z) is var (nx, nz) && site.LootAt(nx, y, nz) is { } loot) return loot;
        return null;
    }

    // A column as the labyrinth counts it: one at the border of the map reaches over it.
    private (int X, int Z) Near(LabyrinthSite site, int x, int z)
    {
        int middleX = (site.Min.X + site.Max.X) / 2, middleZ = (site.Min.Z + site.Max.Z) / 2;
        return (middleX + (int)planet.Islands.Short(x - middleX), middleZ + (int)planet.Islands.Short(z - middleZ));
    }

    // ---- Where they lie ----

    private LabyrinthSite[] FindAll(IReadOnlyList<Labyrinth> kinds)
    {
        var sites = new List<LabyrinthSite>();
        int seed = terrain.Settings.Seed;
        // Shortcuts have the fewest places to choose from.
        foreach (var kind in kinds.OrderByDescending(k => k.Definition.IsShortcut).ThenBy(k => k.Definition.Name, StringComparer.Ordinal))
        {
            // By the name, so that another file does not move them all.
            int salt = kind.Definition.Name.Aggregate(seed ^ 0x1AB7, (hash, c) => hash * 31 + c);
            for (int number = 0; number < kind.Definition.Count; number++)
                for (int attempt = 0; attempt < TriesPerPlace; attempt++)
                {
                    int its = (int)TerrainGenerator.TreeHash(salt, number, attempt);
                    var site = kind.Definition.IsShortcut ? BelowRim(kind, its, sites) : InLand(kind, its, nearStart: kind.Definition.Place == LabyrinthPlace.StartLand && number == 0 && attempt < TriesPerPlace / 2, sites);
                    if (site == null) continue;
                    sites.Add(site);
                    break;
                }
        }
        return [.. sites];
    }

    private static float Roll(int seed, int salt) => (TerrainGenerator.TreeHash(seed, salt, 77) >> 40) / (float)(1 << 24);

    /// <summary>The lattice on which the rooms lie.</summary>
    /// <param name="Along">The direction of the rows, away from the entrance.</param>
    private readonly record struct Frame(Vector2 Middle, Vector2 Along)
    {
        public Vector2 At(MazeShape shape, int column, int row) => Middle + LabyrinthSite.Spacing * ((row - (shape.Rows - 1) / 2f) * Along + (column - (shape.Columns - 1) / 2f) * new Vector2(-Along.Y, Along.X));
    }

    private LabyrinthSite? BelowRim(Labyrinth kind, int seed, List<LabyrinthSite> others)
    {
        var rim = planet.Relief.Rims.FirstOrDefault(r => r.Line == (kind.Definition.Place == LabyrinthPlace.StartRim ? planet.StartRim : planet.FarRim));
        if (rim == null) return null;
        float angle = Roll(seed, 1) * MathF.Tau, radius = rim.Line.Radius(angle, out float change);
        var (sin, cos) = MathF.SinCos(angle);
        Vector2 outwards = new(cos, sin), around = new(-sin, cos), on = rim.Line.Middle + radius * outwards;
        // The line may run aslant.
        outwards = Vector2.Normalize(outwards - change / radius * around);
        if (rim.Line.FromGate(on.X, on.Y) < 300 || others.Any(o => o.Labyrinth == kind && Distance(o, on) < ShortcutsApart)) return null;
        if (rim.Ways.Any(w => Distance(w.Inner, on) < FromHiddenWays + 100 || Distance(w.Outer, on) < FromHiddenWays + 100)) return null;
        return Build(kind, new Frame(on, outwards), seed, others, (mouth, last) => rim.Line.Across(mouth.X, mouth.Y) is var across && (last ? across > OutsideRim : across < -OutsideRim));
    }

    private LabyrinthSite? InLand(Labyrinth kind, int seed, bool nearStart, List<LabyrinthSite> others)
    {
        float period = planet.Grid.Period;
        Vector2 middle;
        if (kind.Definition.Place == LabyrinthPlace.StartLand)
        {
            if (planet.Start is not { } start) return null;
            var (x, z) = planet.Grid.Block(start);
            float most = nearStart ? NearStart : planet.StartRim?.Radii.Max() ?? RimShape.Start.Best;
            var (sin, cos) = MathF.SinCos(Roll(seed, 1) * MathF.Tau);
            middle = new Vector2(x, z) + float.Lerp(NearestStart, most, MathF.Sqrt(Roll(seed, 2))) * new Vector2(cos, sin);
        }
        else middle = new Vector2(Roll(seed, 1) - 0.5f, Roll(seed, 2) - 0.5f) * period;

        float reach = LabyrinthSite.Spacing * MathF.Max(kind.Definition.Columns, kind.Definition.Rows) / 2 + 60;
        if (planet.Height(middle.X, middle.Y) < 3 || planet.WaterDepth(middle.X, middle.Y) > 0) return null;
        float fromStart = planet.StartRim?.Across(middle.X, middle.Y) ?? 0, fromFar = planet.FarRim?.Across(middle.X, middle.Y) ?? -RimShape.Far.Nearest;
        if (MathF.Abs(fromStart) < OutsideRim + reach || MathF.Abs(fromFar) < OutsideRim + reach) return null;
        if (kind.Definition.Place != (fromStart < 0 ? LabyrinthPlace.StartLand : fromFar > 0 ? LabyrinthPlace.FarLands : LabyrinthPlace.MiddleLands)) return null;
        var (s, c) = MathF.SinCos(Roll(seed, 3) * MathF.Tau);
        return Build(kind, new Frame(middle, new Vector2(c, s)), seed, others, (_, _) => true);
    }

    private float Distance(Vector2 a, Vector2 b) => new Vector2(planet.Islands.Short(a.X - b.X), planet.Islands.Short(a.Y - b.Y)).Length();
    private float Distance(LabyrinthSite site, Vector2 at) => Distance(new Vector2(site.Min.X + site.Max.X, site.Min.Z + site.Max.Z) / 2, at);

    private LabyrinthSite? Build(Labyrinth kind, Frame frame, int seed, List<LabyrinthSite> others, Func<Vector2, bool, bool> mayOpen)
    {
        var d = kind.Definition;
        var shape = new MazeShape(d.Columns, d.Rows, d.Levels, d.Climbs, d.Loops, d.Drops);
        float reach = LabyrinthSite.Spacing * new Vector2(d.Columns, d.Rows).Length() / 2;
        if (others.Any(o => Distance(o, frame.Middle) < Apart + reach) || planet.Islands.Middles.Any(i => Distance(new Vector2(i.X, i.Z), frame.Middle) < 100 + reach)) return null;

        float lowest = float.MaxValue;
        for (int column = 0; column < d.Columns; column++)
        for (int row = 0; row < d.Rows; row++)
        {
            var at = frame.At(shape, column, row);
            lowest = MathF.Min(lowest, planet.Height(at.X, at.Y));
            // Nobody wants a lake for a roof so close above.
            if (d.Top == null)
            {
                int x = survey.OnMap(at.X), z = survey.OnMap(at.Y);
                if (terrain.WaterAt(x, z) != PlanetWater.None || planet.WaterDepth(at.X, at.Y) > 0) return null;
                lowest = MathF.Min(lowest, terrain.GroundAt(x, z));
            }
        }
        int top = d.Top ?? (int)lowest - d.Depth, bottom = top - (d.Levels - 1) * LabyrinthSite.LevelHeight;
        if (top > lowest - 24 || bottom < PlanetGround.Mantle + 16) return null;

        int first = shape.Room((int)(Roll(seed, 4) * d.Columns), 0, d.Levels - 1);
        int? last = d.IsShortcut ? shape.Room((int)(Roll(seed, 5) * d.Columns), d.Rows - 1, d.Levels - 1) : null;
        if (Maze.Dig(shape, first, last, seed) is not { } maze) return null;

        var rooms = new LabyrinthRoom[shape.Count];
        for (int room = 0; room < rooms.Length; room++)
        {
            var (column, row, level) = shape.At(room);
            // Rooms above each other keep the same middle, so that one falls through a hole into the room below.
            int stack = row * LabyrinthDefinition.MostRooms + column;
            var at = frame.At(shape, column, row) + 5 * new Vector2(Roll(seed, 100 + stack) - 0.5f, Roll(seed, 200 + stack) - 0.5f);
            // Large halls only where no corridor has to climb.
            bool hall = maze.IsDug(room) && Roll(seed, 300 + room) < 0.3f && maze.Next(room).All(n => shape.At(n.To).Level == level);
            rooms[room] = new LabyrinthRoom(new Vector3(at.X, bottom + level * LabyrinthSite.LevelHeight, at.Y), hall ? 9 : 5.2f + Roll(seed, 400 + room), hall ? 8.5f : 5.5f + 1.5f * Roll(seed, 500 + room));
        }
        if (maze.Rooms.Any(r => IsInCavern(rooms[r].Floor, 24))) return null;

        var ways = new List<LabyrinthWay>();
        foreach (var (room, heading, isLast) in last is { } end ? new[] { (first, -frame.Along, false), (end, frame.Along, true) } : [(first, -frame.Along, false)])
        {
            if (WayUp(rooms[room], heading, seed + room, mouth => mayOpen(mouth, isLast)) is not { } way) return null;
            ways.Add(way);
        }
        return new LabyrinthSite(kind, maze, rooms, ways, seed, blocks.Chest, blocks.Water);
    }

    private bool IsInCavern(Vector3 at, float distance) => terrain.Caverns?.IsNear(new Vector3(survey.OnMap(at.X), at.Y, survey.OnMap(at.Z)), distance) == true;

    /// <summary>Out of a room and then around and up to the first open ground that suits. Null when there is none.</summary>
    private LabyrinthWay? WayUp(LabyrinthRoom room, Vector2 heading, int seed, Func<Vector2, bool> mayOpen)
    {
        int first = (int)(Roll(seed, 10) * 2);
        for (int k = 0; k < 2 * Windings.Length * Turns; k++)
        {
            float turn = (k + first) % 2 == 0 ? 1 : -1, radius = Windings[k / 2 % Windings.Length];
            // Each round leads a little farther away, and so comes out elsewhere.
            var (points, halls) = Wind(room, heading, turn, radius, Lead + k / (2 * Windings.Length) * 5);
            if (survey.Mouth(points, maxDrop: 3.5f) is not { } end || end < 12) continue;
            // On until its floor has come up to the ground.
            while (end + 1 < points.Count && points[end].Y - CavernSite.WayRadius < terrain.GroundAt(survey.OnMap(points[end].X), survey.OnMap(points[end].Z)) + 1) end++;
            var way = points.GetRange(0, end + 1);
            var mouth = way[^1];
            int x = survey.OnMap(mouth.X), z = survey.OnMap(mouth.Z);
            if (!mayOpen(new Vector2(mouth.X, mouth.Z)) || terrain.IsCliff(x, z) || !IsLevel(mouth)) continue;
            if (way.Where((_, i) => i % 5 == 0).Any(p => IsInCavern(p, 9))) continue;
            // Deep below a house or road it is in nobody's way.
            if (terrain.Structures is { } houses && way.Skip(Math.Max(0, way.Count - 30)).Any(p => houses.Blocks(survey.OnMap(p.X), (int)MathF.Floor(p.Y), survey.OnMap(p.Z), 8))) continue;
            return new LabyrinthWay([.. way], [.. halls.Where(h => h < end - 24).Select(h => way[h])], Stones(way, seed));
        }
        return null;
    }

    // Whether one can come to a mouth from most sides.
    private bool IsLevel(Vector3 mouth)
    {
        int level = 0;
        const int sides = 8;
        for (int i = 0; i < sides; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
            int x = survey.OnMap(mouth.X + cos * 8), z = survey.OnMap(mouth.Z + sin * 8), ground = terrain.GroundAt(x, z);
            if (MathF.Abs(ground - mouth.Y) < 8 && ground > terrain.WaterAt(x, z) && !terrain.IsCliff(x, z)) level++;
        }
        return level >= sides - 2;
    }

    private (List<Vector3> Points, List<int> Halls) Wind(LabyrinthRoom room, Vector2 heading, float turn, float radius, float lead)
    {
        var points = new List<Vector3>();
        var halls = new List<int>();
        var at = new Vector2(room.Floor.X, room.Floor.Z);
        float y = room.Floor.Y + CavernSite.WayRadius, angle = MathF.Atan2(heading.Y, heading.X);
        var around = at + heading * lead;
        float highest = terrain.GroundAt(survey.OnMap(around.X), survey.OnMap(around.Y)) + 60;
        for (int i = 0; y < highest; i++)
        {
            points.Add(new Vector3(at.X, y, at.Y));
            at += WayStep * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            if (i * WayStep < lead) continue;
            angle += turn * WayStep / radius;
            int part = i % HallEvery;
            if (part < HallLength) { if (part == HallLength / 2) halls.Add(i); }
            else y += Climb * WayStep;
        }
        return (points, halls);
    }

    private List<StandingStone> Stones(List<Vector3> way, int seed)
    {
        const int most = 7;
        var stones = new List<StandingStone>();
        var mouth = way[^1];
        for (int i = 0; i < most; i++)
        {
            var (sin, cos) = MathF.SinCos((i + Roll(seed, 30 + i) * 0.5f) * MathF.Tau / most);
            float away = CavernSite.WayRadius + 4 + 2 * Roll(seed, 40 + i);
            int x = (int)MathF.Floor(mouth.X + cos * away), z = (int)MathF.Floor(mouth.Z + sin * away), ground = terrain.GroundAt(survey.OnMap(x), survey.OnMap(z));
            // Not in the open way, which goes on in front of the mouth, nor on or under a cliff beside it.
            if (MathF.Abs(ground - mouth.Y) > 6 || ground <= terrain.WaterAt(survey.OnMap(x), survey.OnMap(z))) continue;
            if (way.Any(p => MathF.Abs(p.Y - ground) < 9 && Vector2.Distance(new(p.X, p.Z), new(x + 0.5f, z + 0.5f)) < CavernSite.WayRadius + 1.8f)) continue;
            stones.Add(new StandingStone(x, ground + 1, z, 3 + (int)(Roll(seed, 50 + i) * 3)));
        }
        return stones;
    }
}
