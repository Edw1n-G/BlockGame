using System.Numerics;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Labyrinths;

/// <summary>A room of a labyrinth.</summary>
/// <param name="Floor">The middle of its floor, where a player stands.</param>
public readonly record struct LabyrinthRoom(Vector3 Floor, float Radius, float Height);

/// <summary>A standing stone beside a mouth: its lowest block and its height.</summary>
public readonly record struct StandingStone(int X, int Y, int Z, int Height);

/// <summary>A way from a room up to the surface.</summary>
/// <param name="Points">Its middle from the room to the mouth, <see cref="CavernSite.WayRadius"/> above its floor.</param>
/// <param name="Halls">Where it stays level in a small room.</param>
/// <param name="Closed">So many of its points from the room on have closed rock around them; caves may join the rest.</param>
public sealed record LabyrinthWay(Vector3[] Points, IReadOnlyList<Vector3> Halls, IReadOnlyList<StandingStone> Stones, int Closed)
{
    public Vector3 Mouth => Points[^1];
}

/// <summary>
/// A labyrinth at its place. What it makes of a block follows from its rooms, corridors and ways alone, so a chunk needs no
/// other one, and the floor of a corridor follows its middle exactly, so that one can walk it wherever it leads.
/// Coordinates may reach over the border of the map. Cannot change, so every thread may read it.
/// </summary>
public sealed class LabyrinthSite
{
    /// <summary>Blocks between the middles of two rooms, and between two levels.</summary>
    internal const float Spacing = 34;
    internal const int LevelHeight = 13;
    /// <summary>Blocks of closed rock around everything open.</summary>
    public const int Shell = 3;
    // How deep the water is that breaks a fall.
    private const int PoolDepth = 2;
    private const float HoleRadius = 1.7f, PoolRadius = 3;
    private const float NearRoom = 1, Overlap = 0.7f;

    private enum Kind : byte { Corridor, Room, Hole, Pool, ClosedWay, Way }

    /// <summary>A straight piece with a level floor across it; a room or hole starts and ends at the same place.</summary>
    private readonly record struct Piece(Kind Kind, Vector2 From, Vector2 To, float FloorFrom, float FloorTo, float Half, float Height)
    {
        public float Widest => Half * (Kind is Kind.Hole or Kind.Pool ? 1 : 1.15f);
    }

    /// <summary>What a block belongs to. A higher one goes before a lower one.</summary>
    private enum Part : byte
    {
        None,
        /// <summary>Beside or above a way, which only has to keep water out.</summary>
        Beside,
        /// <summary>Under a way, where there must be ground.</summary>
        Under,
        Shell,
        Open,
        Water
    }

    private readonly Dictionary<(int, int, int), List<Piece>> _pieces = [];
    // What stands in it, by chunk: the index in the chunk and the block.
    private readonly Dictionary<(int, int, int), List<(int Index, ushort Block)>> _things = [];
    private readonly Dictionary<(int X, int Y, int Z), int> _chests = [];
    private readonly Labyrinth _kind;
    private readonly int _seed;

    internal LabyrinthSite(Labyrinth kind, Maze maze, LabyrinthRoom[] rooms, IReadOnlyList<LabyrinthWay> ways, int seed, ushort chest, ushort water)
    {
        (_kind, Maze, Rooms, Ways, _seed) = (kind, maze, rooms, ways, seed);
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        (Min, Max) = (default, default);
        foreach (int room in maze.Rooms)
        {
            var (floor, radius, height) = rooms[room];
            Keep(new Piece(Kind.Room, Flat(floor), Flat(floor), floor.Y, floor.Y, radius, height));
        }
        foreach (var (from, to) in maze.Corridors) Lay(rooms[from], rooms[to], from * 97 + to);
        foreach (int room in maze.Drops)
        {
            var (upper, lower) = (rooms[room], rooms[room - maze.Shape.Columns * maze.Shape.Rows]);
            Keep(new Piece(Kind.Hole, Flat(upper.Floor), Flat(upper.Floor), lower.Floor.Y + 3, lower.Floor.Y + 3, HoleRadius, upper.Floor.Y - lower.Floor.Y - 2));
            if (water != 0) Keep(new Piece(Kind.Pool, Flat(lower.Floor), Flat(lower.Floor), lower.Floor.Y - PoolDepth, lower.Floor.Y - PoolDepth, PoolRadius, PoolDepth));
        }
        foreach (var way in ways)
        {
            const int together = 4;
            for (int i = 0; i < way.Points.Length - 1; i += together)
            {
                var (from, to) = (way.Points[i], way.Points[Math.Min(way.Points.Length - 1, i + together)]);
                Keep(new Piece(i + together < way.Closed ? Kind.ClosedWay : Kind.Way, Flat(from), Flat(to), from.Y - CavernSite.WayRadius, to.Y - CavernSite.WayRadius, CavernSite.WayRadius, 2 * CavernSite.WayRadius));
            }
            foreach (var hall in way.Halls) Keep(new Piece(Kind.ClosedWay, Flat(hall), Flat(hall), hall.Y - CavernSite.WayRadius, hall.Y - CavernSite.WayRadius, 6, 7));
        }
        (Min, Max) = (Whole(low), Whole(high));
        Furnish(chest);

        void Keep(Piece piece)
        {
            float around = piece.Widest + Shell + 1;
            var from = new Vector3(MathF.Min(piece.From.X, piece.To.X) - around, MathF.Min(piece.FloorFrom, piece.FloorTo) - Shell - 1, MathF.Min(piece.From.Y, piece.To.Y) - around);
            var to = new Vector3(MathF.Max(piece.From.X, piece.To.X) + around, MathF.Max(piece.FloorFrom, piece.FloorTo) + piece.Height + Shell + 2, MathF.Max(piece.From.Y, piece.To.Y) + around);
            (low, high) = (Vector3.Min(low, from), Vector3.Max(high, to));
            // One block more, as a chunk looks at the blocks beside it.
            for (int x = (int)MathF.Floor(from.X - 1) >> 4; x <= (int)MathF.Floor(to.X + 1) >> 4; x++)
            for (int y = (int)MathF.Floor(from.Y - 1) >> 4; y <= (int)MathF.Floor(to.Y + 1) >> 4; y++)
            for (int z = (int)MathF.Floor(from.Z - 1) >> 4; z <= (int)MathF.Floor(to.Z + 1) >> 4; z++)
            {
                if (!_pieces.TryGetValue((x, y, z), out var list)) _pieces[(x, y, z)] = list = [];
                list.Add(piece);
            }
        }

        // Level at both rooms, so that nobody has to climb out of them, and bent in between.
        void Lay(LabyrinthRoom from, LabyrinthRoom to, int number)
        {
            const int pieces = 10;
            Vector2 a = Flat(from.Floor), b = Flat(to.Floor), along = Vector2.Normalize(b - a);
            var bend = (a + b) / 2 + 9 * (Roll(number, 1) - 0.5f) * new Vector2(-along.Y, along.X);
            var line = new Vector2[pieces + 1];
            float length = 0;
            for (int i = 0; i <= pieces; i++)
            {
                float t = i / (float)pieces;
                line[i] = (1 - t) * (1 - t) * a + 2 * t * (1 - t) * bend + t * t * b;
                if (i > 0) length += Vector2.Distance(line[i - 1], line[i]);
            }
            float first = from.Radius * 1.15f + NearRoom, last = length - to.Radius * 1.15f - NearRoom;
            // Some are so narrow that one has to squeeze through.
            bool narrow = Roll(number, 2) < 0.25f;
            float half = narrow ? 1.35f : 1.9f + 1.1f * Roll(number, 3), height = narrow ? 3.8f : 4.4f + 1.4f * Roll(number, 4), at = 0;
            for (int i = 1; i <= pieces; i++)
            {
                float next = at + Vector2.Distance(line[i - 1], line[i]);
                Keep(new Piece(Kind.Corridor, line[i - 1], line[i], Level(at), Level(next), half, height));
                at = next;
            }

            float Level(float done) => float.Lerp(from.Floor.Y, to.Floor.Y, Math.Clamp((done - first) / (last - first), 0, 1));
        }
    }

    /// <summary>What kind of labyrinth it is.</summary>
    public Labyrinth Labyrinth => _kind;
    internal Maze Maze { get; }
    /// <summary>All rooms of the lattice; only those that are <see cref="Maze.IsDug"/> are there.</summary>
    public IReadOnlyList<LabyrinthRoom> Rooms { get; }
    /// <summary>The way in, and the way out of one with two mouths.</summary>
    public IReadOnlyList<LabyrinthWay> Ways { get; }
    /// <summary>Where its chests stand.</summary>
    public IEnumerable<(int X, int Y, int Z)> Chests => _chests.Keys;

    /// <summary>Box around everything it may change, last blocks included.</summary>
    public (int X, int Y, int Z) Min { get; }
    public (int X, int Y, int Z) Max { get; }

    private static Vector2 Flat(Vector3 at) => new(at.X, at.Z);
    private static (int, int, int) Whole(Vector3 at) => ((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z));
    private float Roll(int a, int b) => (TerrainGenerator.TreeHash(_seed, a, b) >> 40) / (float)(1 << 24);

    public bool Meets(int minX, int minY, int minZ, int maxX, int maxY, int maxZ) =>
        minX <= Max.X && maxX >= Min.X && minY <= Max.Y && maxY >= Min.Y && minZ <= Max.Z && maxZ >= Min.Z;

    // ---- Blocks ----

    /// <summary>What a piece makes of a column: open from one height to below another; with its shell beside it even where it is not open.</summary>
    private bool Column(in Piece piece, float x, float z, out int floor, out float ceiling, out bool open)
    {
        var at = new Vector2(x + 0.5f, z + 0.5f) - piece.From;
        var way = piece.To - piece.From;
        float along = 0, past = 0, level = piece.FloorFrom;
        if (way != Vector2.Zero)
        {
            float there = Vector2.Dot(at, way) / way.LengthSquared();
            along = Math.Clamp(there, 0, 1);
            past = MathF.Abs(there - along) * way.Length();
            // Beyond its upper end it rises on, so that there is no step to the next piece, but it never goes below its lower one.
            level = MathF.Max(float.Lerp(piece.FloorFrom, piece.FloorTo, there), MathF.Min(piece.FloorFrom, piece.FloorTo));
        }
        float away = Vector2.Distance(at, way * along), half = piece.Half, height = piece.Height;
        bool straight = piece.Kind is Kind.Hole or Kind.Pool;
        if (!straight)
        {
            // Uneven walls, but never so narrow that nobody fits through.
            float size = piece.Kind == Kind.Room ? 9 : 6;
            half = MathF.Max(MathF.Min(half, 1.3f), half * (0.85f + 0.3f * CaveCarver.ValueNoise(_seed ^ 0x3A21, x / size, piece.FloorFrom / size, z / size)));
        }
        (floor, ceiling, open) = ((int)MathF.Floor(level + 0.001f), 0, away < half);
        // A round end would take the rising floor of the next piece away; without any, bends would have gaps.
        if (away >= half + Shell || past > Overlap) return false;
        float round = Math.Clamp(away / half, 0, 1);
        ceiling = floor + (straight ? height : height * (0.55f + 0.45f * MathF.Sqrt(1 - round * round)));
        return true;
    }

    private static Part PartOf(Kind kind, bool open, int floor, float ceiling, int y)
    {
        if (y < floor - Shell || y + 0.5f > ceiling + Shell) return Part.None;
        if (open && y >= floor && y + 0.5f < ceiling) return kind == Kind.Pool ? Part.Water : Part.Open;
        // A hole goes through the floor of one room and the ceiling of the other, whose shells are enough.
        if (kind == Kind.Way) return y < floor ? Part.Under : Part.Beside;
        return Part.Shell;
    }

    private Part PartAt(int x, int y, int z)
    {
        if (!_pieces.TryGetValue((x >> 4, y >> 4, z >> 4), out var near)) return Part.None;
        var part = Part.None;
        foreach (var piece in near)
            if (Column(piece, x, z, out int floor, out float ceiling, out bool open) && PartOf(piece.Kind, open, floor, ceiling, y) is var its && its > part) part = its;
        return part;
    }

    /// <summary>Whether a block is open, or water that breaks a fall.</summary>
    public bool IsOpen(int x, int y, int z) => PartAt(x, y, z) >= Part.Open;

    /// <summary>Digs the part that lies in the chunk at (cx, cy, cz); makes the blocks when it was all air.</summary>
    internal void Place(ref ushort[]? blocks, int cx, int cy, int cz, LabyrinthBlocks known)
    {
        var chunk = (cx >> 4, cy >> 4, cz >> 4);
        if (_pieces.TryGetValue(chunk, out var near))
        {
            // With the blocks around the chunk, which tell where its walls and floors are.
            const int n = 18;
            Span<Part> parts = stackalloc Part[n * n * n];
            parts.Clear();
            foreach (var piece in near)
                for (int x = 0; x < n; x++)
                for (int z = 0; z < n; z++)
                {
                    if (!Column(piece, cx + x - 1, cz + z - 1, out int floor, out float ceiling, out bool open)) continue;
                    for (int y = Math.Max(0, floor - Shell - cy + 1), last = Math.Min(n - 1, (int)ceiling + Shell - cy + 1); y <= last; y++)
                    {
                        ref var part = ref parts[(x * n + y) * n + z];
                        if (PartOf(piece.Kind, open, floor, ceiling, cy + y - 1) is var its && its > part) part = its;
                    }
                }
            for (int x = 1; x < n - 1; x++)
            for (int y = 1; y < n - 1; y++)
            for (int z = 1; z < n - 1; z++)
            {
                int i = (x * n + y) * n + z;
                var part = parts[i];
                if (part == Part.None || blocks is null && part is Part.Open or Part.Beside) continue;
                blocks ??= new ushort[ChunkData.BlockCount];
                ref ushort block = ref blocks[ChunkData.ToIndex(x - 1, y - 1, z - 1)];
                int globalY = cy + y - 1;
                switch (part)
                {
                    case Part.Open: block = 0; break;
                    case Part.Water: block = known.Water; break;
                    // Tunnels above the sea may join the way from the sides, but no water may run into it.
                    case Part.Beside: if (known.IsFluid(block) || globalY < TerrainGenerator.SeaLevel && !known.IsSolid(block)) block = known.Stone; break;
                    case Part.Under: if (!known.IsSolid(block)) block = known.Stone; break;
                    case Part.Shell:
                        if (_kind.Shell != 0) block = _kind.Shell;
                        else if (!known.IsSolid(block)) block = known.Stone;
                        bool isFloor = parts[i + n] == Part.Open;
                        bool isWall = !isFloor && (parts[i - n] == Part.Open || parts[i + 1] == Part.Open || parts[i - 1] == Part.Open || parts[i + n * n] == Part.Open || parts[i - n * n] == Part.Open);
                        if (isFloor && _kind.Floor != 0 && Patch(0x51, cx + x, globalY, cz + z) < _kind.Definition.FloorShare) block = _kind.Floor;
                        else if (isWall && _kind.Wall != 0 && Patch(0x52, cx + x, globalY, cz + z) < _kind.Definition.WallShare) block = _kind.Wall;
                        break;
                }
            }
        }
        if (!_things.TryGetValue(chunk, out var things)) return;
        blocks ??= new ushort[ChunkData.BlockCount];
        foreach (var (index, block) in things) blocks[index] = block;
    }

    // The noise rarely comes near 0 or 1, so it is stretched: a share of 1 covers everything.
    private float Patch(int salt, int x, int y, int z) => (CaveCarver.ValueNoise(_seed ^ salt, x / 4f, y / 4f, z / 4f) - 0.1f) / 0.9f;

    // ---- What stands in it ----

    private void Put(int x, int y, int z, ushort block)
    {
        if (block == 0) return;
        if (!_things.TryGetValue((x >> 4, y >> 4, z >> 4), out var list)) _things[(x >> 4, y >> 4, z >> 4)] = list = [];
        list.Add((ChunkData.ToIndex(x & 15, y & 15, z & 15), block));
    }

    private void Furnish(ushort chest)
    {
        foreach (int number in Maze.Rooms)
        {
            var (middle, radius, _) = Rooms[number];
            if (Roll(number, 20) < _kind.Definition.Lights || number == Maze.Goal && !_kind.Definition.HasTwoEnds)
            {
                // One does not reach across a large hall.
                int lights = radius > 8 ? 4 : 1;
                float first = (Maze.Next(number).Count == 0 ? 0 : Angle(number)) + MathF.PI / 4 + (int)(Roll(number, 21) * 4) * MathF.PI / 2;
                for (int i = 0; i < lights; i++) LightWall(middle, first + i * MathF.Tau / lights);
            }
            bool end = number != Maze.Start && Maze.Next(number).Count == 1 && !Maze.Drops.Contains(number);
            if (chest != 0 && (number == Maze.Goal && !_kind.Definition.HasTwoEnds || end && number != Maze.Goal && Roll(number, 22) < _kind.Definition.Chests)) PutChest(number, chest);
            Grow(number, middle, radius);
        }
        foreach (var way in Ways)
        {
            const int lightEvery = 11;
            for (int i = lightEvery; i < way.Points.Length - 3; i += lightEvery)
            {
                var ahead = way.Points[i + 1] - way.Points[i];
                LightWall(way.Points[i] - new Vector3(0, CavernSite.WayRadius, 0), MathF.Atan2(ahead.Z, ahead.X) + (i / lightEvery % 2 == 0 ? 1 : -1) * MathF.PI / 2);
            }
            foreach (var stone in way.Stones)
                for (int y = -2; y <= stone.Height; y++) Put(stone.X, stone.Y + y, stone.Z, y < stone.Height ? _kind.Mark : _kind.Light);
        }

        float Angle(int room) => Maze.Next(room)[0] is var (to, _) && Rooms[to].Floor - Rooms[room].Floor is var way ? MathF.Atan2(way.Z, way.X) : 0;
    }

    // Into the wall a little above the ground, in a direction.
    private void LightWall(Vector3 floor, float angle)
    {
        if (_kind.Light == 0) return;
        var (sin, cos) = MathF.SinCos(angle);
        for (float away = 1; away < 16; away += 0.5f)
        {
            var (x, y, z) = Whole(floor + new Vector3(cos * away, 2.2f, sin * away));
            if (IsOpen(x, y, z)) continue;
            // Above a step there may be nothing behind it.
            if (PartAt(x, y, z) != Part.None) Put(x, y, z, _kind.Light);
            return;
        }
    }

    private void PutChest(int room, ushort chest)
    {
        var (middle, radius, _) = Rooms[room];
        var behind = Vector3.Normalize(new Vector3(middle.X - Rooms[Maze.Next(room)[0].To].Floor.X, 0, middle.Z - Rooms[Maze.Next(room)[0].To].Floor.Z));
        for (float away = radius * 0.75f; away >= 0; away -= 0.5f)
        {
            var (x, y, z) = Whole(middle + away * behind);
            if (PartAt(x, y, z) != Part.Open || PartAt(x, y + 1, z) != Part.Open || IsOpen(x, y - 1, z)) continue;
            _chests[(x, y, z)] = room;
            Put(x, y, z, chest);
            return;
        }
    }

    private void Grow(int room, Vector3 middle, float radius)
    {
        int reach = (int)radius + 1, number = 0;
        foreach (var (growth, block) in _kind.Growths)
        {
            number++;
            for (int dx = -reach; dx <= reach; dx++)
            for (int dz = -reach; dz <= reach; dz++)
            {
                var (x, y, z) = Whole(middle + new Vector3(dx, 0.5f, dz));
                int salt = (room * 64 + dx + reach) * 64 + dz + reach;
                if (Roll(salt, number) >= growth.Chance || PartAt(x, y, z) != Part.Open || IsOpen(x, y - 1, z) || _chests.ContainsKey((x, y, z)) || IsOnCorridor(x, y, z, 1)) continue;
                int high = y;
                while (PartAt(x, high, z) == Part.Open) high++;
                int length = Math.Min(growth.MinLength + (int)(Roll(salt, number + 40) * (growth.MaxLength - growth.MinLength + 1)), (high - y) * 2 / 3);
                bool hang = growth.Ceiling && Roll(salt, number + 80) < 0.5f;
                for (int i = 0; i < length; i++) Put(x, hang ? high - 1 - i : y + i, z, block);
            }
        }
    }

    private bool IsOnCorridor(int x, int y, int z, float beside)
    {
        foreach (var piece in _pieces[(x >> 4, y >> 4, z >> 4)])
        {
            if (piece.Kind == Kind.Room) continue;
            var at = new Vector2(x + 0.5f, z + 0.5f) - piece.From;
            var way = piece.To - piece.From;
            float along = way == Vector2.Zero ? 0 : Math.Clamp(Vector2.Dot(at, way) / way.LengthSquared(), 0, 1);
            if (Vector2.Distance(at, way * along) < piece.Widest + beside) return true;
        }
        return false;
    }

    /// <summary>What an untouched chest at a place holds; null when none of its chests stands there.</summary>
    internal IReadOnlyList<(ushort Block, int Count)>? LootAt(int x, int y, int z)
    {
        if (!_chests.ContainsKey((x, y, z))) return null;
        var loot = new List<(ushort, int)>();
        for (int entry = 0; entry < _kind.Loot.Count; entry++)
        {
            // By its line in the file, as block ids shift when blocks are added.
            var (block, count, chance) = _kind.Loot[entry];
            ulong roll = TerrainGenerator.TreeHash(_seed ^ entry * 7919, x * 64 + y, z);
            if ((roll >> 40) / (float)(1 << 24) < chance) loot.Add((block, 1 + (int)(roll % (ulong)count)));
        }
        return loot;
    }

    /// <summary>Whether a plant whose base is at a block would stand in or over a mouth.</summary>
    internal bool IsAtMouth(int x, int y, int z, int distance)
    {
        foreach (var way in Ways)
        {
            var mouth = way.Mouth;
            if (MathF.Abs(x - mouth.X) > 40 || MathF.Abs(z - mouth.Z) > 40) continue;
            float clear = CavernSite.WayRadius * 1.15f + distance;
            // Only the last steps run so close below the ground that they open it.
            for (int i = way.Points.Length - 1; i >= 0 && way.Points[i].Y > y - 2 * CavernSite.WayRadius - 4; i--)
            {
                var p = way.Points[i];
                float dx = p.X - x - 0.5f, dz = p.Z - z - 0.5f;
                if (dx * dx + dz * dz < clear * clear && MathF.Abs(p.Y - y) < 2 * CavernSite.WayRadius + 4) return true;
            }
            if (way.Stones.Any(s => Math.Abs(s.X - x) <= distance && Math.Abs(s.Z - z) <= distance && y < s.Y + s.Height + 2)) return true;
        }
        return false;
    }
}

/// <summary>The blocks every labyrinth needs to know.</summary>
internal sealed record LabyrinthBlocks(ushort Stone, ushort Water, ushort Chest, Func<ushort, bool> IsSolid, Func<ushort, bool> IsFluid);
