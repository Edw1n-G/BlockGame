using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Planet.Deep;

namespace EdwinCraft.Core.Terrain.Labyrinths;

/// <summary>
/// Where the labyrinths of a planet lie: shortcuts below its rims and dungeons at every stage of the way. About where is
/// decided for all at once from the map alone; one is laid out when the first chunk near it is made. A pure function of the planet, the seed and the files, so a server and its clients
/// agree without loading anything. Only full-resolution chunks show them. Thread safe.
/// </summary>
public sealed class LabyrinthPlacement
{
    /// <summary>So far from the line of a rim its cliffs have surely ended.</summary>
    private const float OutsideRim = RimLine.Half + 20;
    /// <summary>Climb of a way per block, which one walks up without jumping much.</summary>
    private const float Climb = 0.5f;
    /// <summary>A labyrinth in a rim has so much rock above the floor of its uppermost level, and begins so far outside the rock.</summary>
    private const int RoofAbove = 15;
    private const float InFront = 16;
    /// <summary>Those in the start rim lie so much farther from its cliff than its middle.</summary>
    private const float IntoStartRim = 16;
    private const float WayStep = 1.5f;
    /// <summary>A way leads so far from its room before it winds, and stays level in a small hall every so many points.</summary>
    private const float Lead = 27;
    private const int HallEvery = 70, HallLength = 8;
    /// <summary>Blocks between two labyrinths, between two shortcuts below a rim, and from a mouth to the hidden ways over it.</summary>
    private const float Apart = 320, ShortcutsApart = 1300, FromHiddenWays = 280;
    /// <summary>The first dungeon of the start land lies at most so far from where players start, and no nearer than the other.</summary>
    private const float NearStart = 750, NearestStart = 180;
    internal const int CavesKeepAway = 34;
    private const int TriesPerPlace = 200, Attempts = 10, Turns = 8;
    // Blocks a dungeon is laid deeper with every attempt; most of what is in the way lies close below the ground.
    private const int Deeper = 8;
    /// <summary>So far a labyrinth is moved at most when it does not fit, and so far a way leads from its room at most.</summary>
    private const float Shifted = 50, WayReach = 150;
    private static readonly float[] Windings = [17, 23, 30];

    private readonly TerrainGenerator terrain;
    private readonly PlanetAtlas planet;
    private readonly LabyrinthBlocks blocks;
    private readonly WaySurvey survey;
    private readonly Spot[] _spots;

    /// <summary>About where a labyrinth lies; its site is null where the ground offers no way in after all.</summary>
    /// <param name="Reach">Nothing of it is farther away.</param>
    private sealed record Spot(Labyrinth Kind, Vector2 Middle, float Reach, Lazy<LabyrinthSite?> Site);

    internal LabyrinthPlacement(TerrainGenerator terrain, PlanetAtlas planet, IReadOnlyList<Labyrinth> kinds, LabyrinthBlocks blocks)
    {
        (this.terrain, this.planet, this.blocks, survey) = (terrain, planet, blocks, new WaySurvey(terrain));
        _spots = FindAll(kinds);
    }

    /// <summary>All labyrinths of the planet, those nobody has come near included.</summary>
    public IReadOnlyList<LabyrinthSite> Sites => [.. _spots.AsParallel().AsOrdered().Select(s => s.Site.Value).OfType<LabyrinthSite>()];

    /// <summary>Digs the part of the labyrinths that lies in a full-resolution chunk; makes the blocks when it was all air.</summary>
    public void Place(ChunkCoord coord, ref ushort[]? chunk)
    {
        foreach (var spot in _spots)
        {
            if (SiteNear(spot, coord.X * 16, coord.Z * 16, 16, out int x, out int z) is { } site && site.Meets(x, coord.Y * 16, z, x + 15, coord.Y * 16 + 15, z + 15)) site.Place(ref chunk, x, coord.Y * 16, z, blocks);
        }
    }

    /// <summary>
    /// The mouths of shortcuts near a full-resolution chunk, as its coordinates count them. No other cave comes closer than
    /// <see cref="CavesKeepAway"/>, or one would take it for the way in, or get lost in it right behind the entrance.
    /// </summary>
    internal List<Vector3>? MouthsNear(int startX, int startY, int startZ)
    {
        List<Vector3>? mouths = null;
        foreach (var spot in _spots)
        {
            if (!spot.Kind.Definition.IsShortcut || SiteNear(spot, startX, startZ, 16 + CavesKeepAway, out int x, out int z) is not { } site) continue;
            foreach (var way in site.Ways)
            {
                var mouth = way.Mouth + new Vector3(startX - x, 0, startZ - z);
                if (Vector3.Distance(mouth, new Vector3(startX + 8, startY + 8, startZ + 8)) < CavesKeepAway + 14) (mouths ??= []).Add(mouth);
            }
        }
        return mouths;
    }

    /// <summary>Whether a plant whose base is at this block (canonical coordinates) would stand in or over a mouth.</summary>
    public bool Blocks(int x, int y, int z, int distance)
    {
        foreach (var spot in _spots)
        {
            if (SiteNear(spot, x, z, distance, out int nx, out int nz) is { } site && site.Meets(nx - distance, y, nz - distance, nx + distance, y, nz + distance) && site.IsAtMouth(nx, y, nz, distance)) return true;
        }
        return false;
    }

    /// <summary>What an untouched chest at this block (canonical coordinates) holds; null when none of a labyrinth stands there.</summary>
    public IReadOnlyList<(ushort Block, int Count)>? LootAt(int x, int y, int z)
    {
        foreach (var spot in _spots)
            if (SiteNear(spot, x, z, 0, out int nx, out int nz)?.LootAt(nx, y, nz) is { } loot) return loot;
        return null;
    }

    // The labyrinth a column may belong to, and the column as it counts them: one at the border of the map reaches over it.
    private LabyrinthSite? SiteNear(Spot spot, int x, int z, int beside, out int nearX, out int nearZ)
    {
        int middleX = (int)spot.Middle.X, middleZ = (int)spot.Middle.Y;
        (nearX, nearZ) = (middleX + (int)planet.Islands.Short(x - middleX), middleZ + (int)planet.Islands.Short(z - middleZ));
        return Math.Abs(nearX - middleX) > spot.Reach + beside || Math.Abs(nearZ - middleZ) > spot.Reach + beside ? null : spot.Site.Value;
    }

    // ---- Where they lie ----

    private Spot[] FindAll(IReadOnlyList<Labyrinth> kinds)
    {
        var spots = new List<Spot>();
        int seed = terrain.Settings.Seed;
        // The way down to the sea has a single place, and shortcuts have the fewest to choose from.
        foreach (var kind in kinds.OrderByDescending(k => k.Definition.Place == LabyrinthPlace.SeaShore).ThenByDescending(k => k.Definition.IsDescent).ThenByDescending(k => k.Definition.IsShortcut).ThenBy(k => k.Definition.Name, StringComparer.Ordinal))
        {
            // By the name, so that another file does not move them all.
            int salt = kind.Definition.Name.Aggregate(seed ^ 0x1AB7, (hash, c) => hash * 31 + c);
            float lattice = LabyrinthSite.Spacing * new Vector2(kind.Definition.Columns, kind.Definition.Rows).Length() / 2;
            for (int number = 0; number < kind.Definition.Count; number++)
                for (int attempt = 0; attempt < TriesPerPlace; attempt++)
                {
                    int its = (int)TerrainGenerator.TreeHash(salt, number, attempt);
                    bool nearStart = kind.Definition.Place == LabyrinthPlace.StartLand && number == 0 && attempt < TriesPerPlace / 2;
                    var layOut = kind.Definition.IsDescent ? Down(kind, its, out var middle) : kind.Definition.IsShortcut ? BelowRim(kind, its, spots, out middle) : InLand(kind, its, nearStart, lattice, out middle);
                    if (layOut == null || !kind.Definition.IsDescent && IsNearSea(middle, lattice) || spots.Any(s => Distance(s.Middle, middle) < Apart + lattice) || planet.Islands.Middles.Any(i => Distance(new Vector2(i.X, i.Z), middle) < 100 + Shifted + lattice)) continue;
                    spots.Add(new Spot(kind, middle, lattice + Shifted + WayReach, new(layOut)));
                    break;
                }
        }
        return [.. spots];
    }

    private bool IsNearSea(Vector2 at, float lattice) => terrain.Deep is { } deep && Distance(deep.Map.Sea, at) < DeepMap.SeaWidest + Shifted + lattice;

    private static float Roll(int seed, int salt) => (TerrainGenerator.TreeHash(seed, salt, 77) >> 40) / (float)(1 << 24);

    /// <summary>The lattice on which the rooms lie.</summary>
    /// <param name="Along">The direction of the rows, away from the entrance.</param>
    private readonly record struct Frame(Vector2 Middle, Vector2 Along)
    {
        public Vector2 At(MazeShape shape, int column, int row) => Middle + LabyrinthSite.Spacing * ((row - (shape.Rows - 1) / 2f) * Along + (column - (shape.Columns - 1) / 2f) * new Vector2(-Along.Y, Along.X));
    }

    private Func<LabyrinthSite?>? BelowRim(Labyrinth kind, int seed, List<Spot> others, out Vector2 middle)
    {
        middle = default;
        var rim = planet.Relief.Rims.FirstOrDefault(r => r.Line == (kind.Definition.Place == LabyrinthPlace.StartRim ? planet.StartRim : planet.FarRim));
        if (rim == null) return null;
        // The foot of the cliff around the start is hollowed out in places.
        float inwards = rim.Line.Shape.AtCities ? 0 : IntoStartRim;
        float angle = Roll(seed, 1) * MathF.Tau;
        var on = middle = At(angle).Middle;
        if (rim.Line.FromGate(on.X, on.Y) < 300 || others.Any(o => o.Kind == kind && Distance(o.Middle, on) < ShortcutsApart)) return null;
        if (rim.Ways.Any(w => Distance(w.Inner, on) < FromHiddenWays || Distance(w.Outer, on) < FromHiddenWays)) return null;
        // On both sides there must be land to come out on.
        var along = At(angle).Along;
        for (int side = -1; side <= 1; side += 2)
            if (on + side * 135 * along is var beside && !IsLand(beside)) return null;
        // Rather a little farther along the rim than with few levels.
        return () => LayOut(Math.Min(3, kind.Definition.Levels)) ?? LayOut(2);

        LabyrinthSite? LayOut(int leastLevels) => Try(attempt => Through(kind, At(angle + (Roll(seed, 60 + attempt) - 0.5f) * 2 * Shifted / rim.Line.Radius(angle, out _)), seed + attempt, leastLevels,
            (mouth, last) => rim.Line.Across(mouth.X, mouth.Y) is var across && (last ? across > RimLine.Half + 5 : across < -RimLine.Half - 5)));

        Frame At(float angle)
        {
            float radius = rim.Line.Radius(angle, out float change);
            var (sin, cos) = MathF.SinCos(angle);
            Vector2 outwards = new(cos, sin), around = new(-sin, cos);
            // The line may run aslant.
            var along = Vector2.Normalize(outwards - change / radius * around);
            return new Frame(rim.Line.Middle + radius * outwards + inwards * along, along);
        }
    }

    private Func<LabyrinthSite?>? InLand(Labyrinth kind, int seed, bool nearStart, float lattice, out Vector2 middle)
    {
        middle = new Vector2(Roll(seed, 1) - 0.5f, Roll(seed, 2) - 0.5f) * planet.Grid.Period;
        if (kind.Definition.Place == LabyrinthPlace.StartLand)
        {
            if (planet.Start is not { } start) return null;
            var (x, z) = planet.Grid.Block(start);
            float most = nearStart ? NearStart : planet.StartRim?.Radii.Max() ?? RimShape.Start.Best;
            var (sin, cos) = MathF.SinCos(Roll(seed, 1) * MathF.Tau);
            middle = new Vector2(x, z) + float.Lerp(NearestStart, most, MathF.Sqrt(Roll(seed, 2))) * new Vector2(cos, sin);
        }
        if (!IsLand(middle)) return null;
        float fromStart = planet.StartRim?.Across(middle.X, middle.Y) ?? 0, fromFar = planet.FarRim?.Across(middle.X, middle.Y) ?? -RimShape.Far.Nearest;
        if (MathF.Min(MathF.Abs(fromStart), MathF.Abs(fromFar)) < OutsideRim + Shifted + lattice + WayReach / 2) return null;
        if (kind.Definition.Place != (fromStart < 0 ? LabyrinthPlace.StartLand : fromFar > 0 ? LabyrinthPlace.FarLands : LabyrinthPlace.MiddleLands)) return null;
        // No sea or lake for a roof close above.
        for (int i = 0; i < Turns; i++)
            if (MathF.SinCos(i * MathF.Tau / Turns) is var (s, c) && !IsLand(middle + lattice * new Vector2(c, s))) return null;
        var at = middle;
        return () => Try(attempt =>
        {
            var (sin, cos) = MathF.SinCos(Roll(seed, 3 + 60 * attempt) * MathF.Tau);
            return Build(kind, new Frame(at + attempt * 2 * Shifted / Attempts * new Vector2(Roll(seed, 80 + attempt) - 0.5f, Roll(seed, 100 + attempt) - 0.5f), new Vector2(cos, sin)), seed + attempt, (_, _) => true, attempt * Deeper);
        });
    }

    // From the surface to the shore of the boss sea, or through the closed rock into the wall of the deep world.
    private Func<LabyrinthSite?>? Down(Labyrinth kind, int seed, out Vector2 middle)
    {
        middle = default;
        if (terrain.Deep?.Map is not { } deep) return null;
        var d = kind.Definition;
        float length = LabyrinthSite.Spacing * (d.Rows - 1) / 2f;
        if (d.Place == LabyrinthPlace.SeaShore)
        {
            var end = deep.Sea - (DeepMap.ShoreAt - 6) * deep.Outwards;
            var at = middle = deep.Sea - (DeepMap.SeaWidest + 22 + length) * deep.Outwards;
            return () => Try(attempt => Build(kind, new Frame(at, deep.Outwards), seed + attempt, (mouth, _) => planet.FarRim!.Across(mouth.X, mouth.Y) < -OutsideRim, end: new Vector3(end.X, DeepMap.Shore, end.Y)));
        }
        float angle = Roll(seed, 1) * MathF.Tau;
        var outwards = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        // Where the wall of the hollow begins to rise.
        float away = DeepMap.Widest;
        while (away > DeepMap.Radius / 2 && deep.EdgeAt(away * outwards) < 75) away -= 2;
        var foot = deep.Middle + away * outwards;
        var around = middle = foot + (110 + length) * outwards;
        float across = planet.FarRim!.Across(around.X, around.Y);
        if (!IsLand(around) || across < OutsideRim + length + WayReach / 2 || Distance(deep.Sea, foot) < 2 * DeepMap.SeaWidest) return null;
        var ground = deep.At(foot.X, foot.Y);
        if (!ground.IsOpen || ground.Water != PlanetWater.None || ground.Falls || ground.Ceiling - ground.Floor < 12) return null;
        // Nor may a lake or river lie on the last steps.
        for (int i = 1; i < 4; i++) if (deep.At(foot.X - 5 * i * outwards.X, foot.Y - 5 * i * outwards.Y).Water != PlanetWater.None) return null;
        return () => Try(attempt => Build(kind, new Frame(around, -outwards), seed + attempt, (mouth, _) => planet.FarRim.Across(mouth.X, mouth.Y) > OutsideRim, end: new Vector3(foot.X, MathF.Ceiling(ground.Floor - 0.5f), foot.Y)));
    }

    private bool IsLand(Vector2 at) => planet.Height(at.X, at.Y) > 3 && planet.WaterDepth(at.X, at.Y) <= 0;

    // A cavern or a house may be in the way, which only the ground itself tells. Then it is turned, moved a little and laid deeper.
    private static LabyrinthSite? Try(Func<int, LabyrinthSite?> build)
    {
        for (int attempt = 0; attempt < Attempts; attempt++) if (build(attempt) is { } site) return site;
        return null;
    }

    private float Distance(Vector2 a, Vector2 b) => new Vector2(planet.Islands.Short(a.X - b.X), planet.Islands.Short(a.Y - b.Y)).Length();

    private LabyrinthSite? Build(Labyrinth kind, Frame frame, int seed, Func<Vector2, bool, bool> mayOpen, int deeper = 0, Vector3? end = null)
    {
        var d = kind.Definition;
        var shape = new MazeShape(d.Columns, d.Rows, d.Levels, d.Climbs, d.Loops, d.Drops);
        float lowest = float.MaxValue;
        for (int column = 0; column < d.Columns; column++)
        for (int row = 0; row < d.Rows; row++)
        {
            var at = frame.At(shape, column, row);
            lowest = MathF.Min(lowest, planet.Height(at.X, at.Y));
            // Nobody wants a lake for a roof so close above.
            if (d.Top == null || d.IsDescent)
            {
                int x = survey.OnMap(at.X), z = survey.OnMap(at.Y);
                // One that leads down lies deep below its bed.
                if (!d.IsDescent && (terrain.WaterAt(x, z) != PlanetWater.None || planet.WaterDepth(at.X, at.Y) > 0)) return null;
                lowest = MathF.Min(lowest, terrain.GroundAt(x, z));
            }
        }
        int top = end is { } lowerEnd ? (int)lowerEnd.Y + (d.Levels - 1) * LabyrinthSite.LevelHeight : d.Top ?? (int)lowest - d.Depth - deeper, bottom = top - (d.Levels - 1) * LabyrinthSite.LevelHeight;
        if (top > lowest - 24 || end == null && bottom < PlanetGround.Mantle + 16) return null;

        int first = shape.Room((int)(Roll(seed, 4) * d.Columns), 0, d.Levels - 1);
        int? last = end != null ? shape.Room(d.Columns / 2, d.Rows - 1, 0) : null;
        if (Maze.Dig(shape, first, last, seed) is not { } maze) return null;

        var rooms = Rooms(maze, frame, bottom, seed);
        if (rooms == null || WayUp(rooms[first], -frame.Along, seed + first, mouth => mayOpen(mouth, false)) is not { } up) return null;
        return new LabyrinthSite(kind, maze, rooms, end is { } foot ? [up, WayTo(rooms[last!.Value], foot, terrain.Deep!.Map)] : [up], seed, blocks.Chest, blocks.Water);
    }

    // Inside the rock of a rim, from the ground in front of its lower side up to that of the higher one.
    private LabyrinthSite? Through(Labyrinth kind, Frame frame, int seed, int leastLevels, Func<Vector2, bool, bool> mayOpen)
    {
        var d = kind.Definition;
        float into = d.Place == LabyrinthPlace.StartRim ? IntoStartRim : 0;
        float inner = Ground(frame.Middle - (RimLine.Half + InFront + into) * frame.Along), outer = Ground(frame.Middle + (RimLine.Half + InFront) * frame.Along);
        float roof = float.MaxValue, half = LabyrinthSite.Spacing / 2;
        // Between the rooms as well, as a gorge may cut into the rock.
        for (float across = -d.Columns; across <= d.Columns; across++)
        for (float along = -d.Rows; along <= d.Rows; along++)
            roof = MathF.Min(roof, Ground(frame.Middle + half * (along * (d.Rows - 0.6f) / d.Rows * frame.Along + across * (d.Columns - 0.6f) / d.Columns * new Vector2(-frame.Along.Y, frame.Along.X))));
        int bottom = (int)MathF.Min(inner, outer) + 1, highest = (int)MathF.Min(MathF.Max(inner, outer) + 1, roof - RoofAbove);
        int levels = Math.Min(d.Levels, (highest - bottom) / LabyrinthSite.LevelHeight + 1);
        if (levels < leastLevels) return null;

        var shape = new MazeShape(d.Columns, d.Rows, levels, d.Climbs, d.Loops, d.Drops);
        int first = shape.Room((int)(Roll(seed, 4) * d.Columns), 0, inner < outer ? 0 : levels - 1), last = shape.Room((int)(Roll(seed, 5) * d.Columns), d.Rows - 1, inner < outer ? levels - 1 : 0);
        if (Maze.Dig(shape, first, last, seed) is not { } maze || Rooms(maze, frame, bottom, seed) is not { } rooms) return null;
        if (Way(first, -frame.Along, false) is not { } enter || Way(last, frame.Along, true) is not { } leave) return null;
        return new LabyrinthSite(kind, maze, rooms, [enter, leave], seed, blocks.Chest, blocks.Water);

        float Ground(Vector2 at) => Foot(at.X, at.Y);
        LabyrinthWay? Way(int room, Vector2 heading, bool isLast) => WayOut(rooms[room], heading, seed + room, at => mayOpen(at, isLast)) ?? WayUp(rooms[room], heading, seed + room, at => mayOpen(at, isLast));
    }

    // The rooms of a maze at their places; null when a cavern is in the way.
    private LabyrinthRoom[]? Rooms(Maze maze, Frame frame, int bottom, int seed)
    {
        var shape = maze.Shape;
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
        return maze.Rooms.Any(r => IsInCavern(rooms[r].Floor, 24)) ? null : rooms;
    }

    private bool IsInCavern(Vector3 at, float distance) => terrain.Caverns?.IsNear(new Vector3(survey.OnMap(at.X), at.Y, survey.OnMap(at.Z)), distance) == true;

    // Straight on towards a place in the open, and there it ends, or its walls would stand around in it.
    private static LabyrinthWay WayTo(LabyrinthRoom room, Vector3 end, DeepMap deep)
    {
        var from = room.Floor;
        int steps = (int)MathF.Ceiling(Vector3.Distance(from, end) / WayStep);
        var points = Enumerable.Range(0, steps + 1).Select(i => Vector3.Lerp(from, end, i / (float)steps)).ToList();
        // Not where it would come out high above the ground.
        int open = points.FindIndex(p => deep.IsOpen(p.X, p.Y + 1, p.Z) && deep.IsOpen(p.X, p.Y + 4, p.Z) && !deep.IsOpen(p.X, p.Y - 2, p.Z));
        var way = points.Take(open < 0 ? points.Count : open + 2).Select(p => p + new Vector3(0, CavernSite.WayRadius, 0)).ToArray();
        return new LabyrinthWay(way, [], [], way.Length - 6);
    }

    /// <summary>Out of a room and then around and up to the first open ground that suits. Null when there is none.</summary>
    private LabyrinthWay? WayUp(LabyrinthRoom room, Vector2 heading, int seed, Func<Vector2, bool> mayOpen)
    {
        int first = (int)(Roll(seed, 10) * 2), sea = TerrainGenerator.SeaLevel + terrain.LiftAt(room.Floor.X, room.Floor.Z);
        for (int k = 0; k < 2 * Windings.Length * Turns; k++)
        {
            float turn = (k + first) % 2 == 0 ? 1 : -1, radius = Windings[k / 2 % Windings.Length];
            // Each round leads a little farther away, and so comes out elsewhere.
            var (points, halls) = Wind(room, heading, turn, radius, Lead + k / (2 * Windings.Length) * 5);
            if (survey.Mouth(points, sea, maxDrop: 3.5f) is not { } end || end < 12) continue;
            // On until its floor has come up to the ground.
            while (end + 1 < points.Count && points[end].Y - CavernSite.WayRadius < terrain.GroundAt(survey.OnMap(points[end].X), survey.OnMap(points[end].Z)) + 1) end++;
            var way = points.GetRange(0, end + 1);
            var mouth = way[^1];
            int x = survey.OnMap(mouth.X), z = survey.OnMap(mouth.Z);
            if (!mayOpen(new Vector2(mouth.X, mouth.Z)) || terrain.IsCliff(x, z) || !IsLevel(mouth)) continue;
            if (way.Where((_, i) => i % 5 == 0).Any(p => IsInCavern(p, 9))) continue;
            // Deep below a house or road it is in nobody's way.
            if (terrain.Structures is { } houses && way.Skip(Math.Max(0, way.Count - 30)).Any(p => houses.Blocks(survey.OnMap(p.X), (int)MathF.Floor(p.Y), survey.OnMap(p.Z), 8))) continue;
            return new LabyrinthWay([.. way], [.. halls.Where(h => h < end - 24).Select(h => way[h])], Stones(way, seed), Closed(way));
        }
        return null;
    }

    // Straight out of a rim to the ground in front of it, a little up or down. Null where that is no good place to come in.
    private LabyrinthWay? WayOut(LabyrinthRoom room, Vector2 heading, int seed, Func<Vector2, bool> mayOpen)
    {
        const float farthest = 110;
        var from = new Vector2(room.Floor.X, room.Floor.Z);
        foreach (float turn in new[] { 0, 0.3f, -0.3f, 0.6f, -0.6f })
        {
            var (sin, cos) = MathF.SinCos(turn);
            var ahead = new Vector2(heading.X * cos - heading.Y * sin, heading.X * sin + heading.Y * cos);
            for (float away = Lead; away <= farthest; away += WayStep)
            {
                var at = from + away * ahead;
                float floor = Foot(at.X, at.Y) + 1;
                if (!mayOpen(at) || MathF.Abs(floor - room.Floor.Y) > Climb * (away - 12)) continue;
                int steps = (int)(away / WayStep);
                var way = Enumerable.Range(0, steps + 1).Select(i => new Vector3(from.X + i * WayStep * ahead.X,
                    float.Lerp(room.Floor.Y, floor, Math.Clamp((i * WayStep - 12) / (away - 12), 0, 1)) + CavernSite.WayRadius, from.Y + i * WayStep * ahead.Y)).ToList();
                // Where the foot of a cliff is hollowed out, one comes out below the rock and walks on along the ground.
                int open = way.FindIndex(p => Foot(p.X, p.Z) <= p.Y + CavernSite.WayRadius + 2);
                if (open < 12) break;
                if (way.Skip(open + 6).Any(p => MathF.Abs(Foot(p.X, p.Z) + 1 + CavernSite.WayRadius - p.Y) > 3)) continue;
                int outside = way.FindIndex(open + 3 < way.Count ? open + 3 : open, p => MathF.Abs(Foot(p.X, p.Z) + 1 + CavernSite.WayRadius - p.Y) < 1) + 2;
                if (outside < 2 || outside > open + 16) continue;
                if (way.Count > outside) way.RemoveRange(outside, way.Count - outside);
                var mouth = way[^1];
                if (!IsLevel(mouth) || terrain.Structures is { } houses && houses.Blocks(survey.OnMap(mouth.X), (int)floor, survey.OnMap(mouth.Z), 8)) continue;
                return new LabyrinthWay([.. way], [], Stones(way, seed), Closed(way));
            }
        }
        return null;
    }

    // The ground one stands on, which under an overhang is its foot and not its top.
    private float Foot(float x, float z)
    {
        int mapX = survey.OnMap(x), mapZ = survey.OnMap(z);
        var land = planet.Relief.At(mapX, mapZ, planet.Unlifted(mapX, mapZ));
        return land.HasArch ? MathF.Floor(land.Height) : terrain.GroundAt(mapX, mapZ);
    }

    // Up to where a way comes near the open.
    private int Closed(List<Vector3> way)
    {
        int open = way.FindIndex(p => Foot(p.X, p.Z) < p.Y + CavernSite.WayRadius + LabyrinthSite.Shell + 1);
        return open < 0 ? way.Count : open;
    }

    // Whether one can come to a mouth from most sides.
    private bool IsLevel(Vector3 mouth)
    {
        int level = 0;
        const int sides = 8;
        for (int i = 0; i < sides; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
            int x = survey.OnMap(mouth.X + cos * 8), z = survey.OnMap(mouth.Z + sin * 8), ground = (int)MathF.Floor(Foot(x, z));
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
