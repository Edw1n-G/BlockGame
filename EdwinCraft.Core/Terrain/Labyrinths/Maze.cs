namespace EdwinCraft.Core.Terrain.Labyrinths;

/// <summary>How a <see cref="Maze"/> is dug.</summary>
/// <param name="Columns">Most rooms side by side, <paramref name="Rows"/> behind each other and <paramref name="Levels"/> above each other.</param>
/// <param name="Climbs">How much more often a corridor leads to another level than it stays; 1 for as often.</param>
/// <param name="Loops">Share of the corridors left over that are dug as well, so that there is more than one way.</param>
/// <param name="Drops">Share of the rooms with a hole in the floor that leads into the room below.</param>
internal readonly record struct MazeShape(int Columns, int Rows, int Levels, float Climbs, float Loops, float Drops)
{
    public int Count => Columns * Rows * Levels;
    public int Room(int column, int row, int level) => (level * Rows + row) * Columns + column;
    public (int Column, int Row, int Level) At(int room) => (room % Columns, room / Columns % Rows, room / (Columns * Rows));
}

/// <summary>
/// Which rooms of a labyrinth are joined, without any blocks: rooms on a lattice, corridors to the next column or row, level
/// or up to the level above, and holes one can fall through. From every room at most one corridor leaves in each of
/// the four directions, and no two cross, so corridors only meet in rooms. Cannot change.
/// </summary>
internal sealed class Maze
{
    private static readonly (int Column, int Row)[] Directions = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    private readonly bool[] _dug;
    private readonly List<(int To, int Direction)>[] _next;

    private Maze(MazeShape shape, int start)
    {
        (Shape, Start) = (shape, start);
        _dug = new bool[shape.Count];
        _next = [.. Enumerable.Range(0, shape.Count).Select(_ => new List<(int, int)>())];
    }

    public MazeShape Shape { get; }
    public int Start { get; }
    /// <summary>The room at the other end, or the one farthest from the start.</summary>
    public int Goal { get; private set; }
    /// <summary>Corridors from the start to the goal on the shortest way.</summary>
    public int Steps { get; private set; }

    /// <summary>Rooms with more than one way on.</summary>
    public int Forks => _next.Count(n => n.Count > 2);
    public int DeadEnds => Rooms.Count(r => _next[r].Count == 1 && r != Start && r != Goal);

    public bool IsDug(int room) => _dug[room];
    public IEnumerable<int> Rooms => Enumerable.Range(0, _dug.Length).Where(IsDug);
    /// <summary>The rooms a corridor leads to, and in which of four directions: along the columns, the rows, and back.</summary>
    public IReadOnlyList<(int To, int Direction)> Next(int room) => _next[room];
    public IEnumerable<(int From, int To)> Corridors => Rooms.SelectMany(from => _next[from].Where(n => from < n.To).Select(n => (from, n.To)));
    /// <summary>Rooms with a hole in the floor above another room.</summary>
    public IReadOnlyList<int> Drops { get; private set; } = [];

    /// <summary>
    /// Digs several mazes and keeps the one with the longest shortest way and the most rooms where one has to choose. Null when none reaches the goal.
    /// </summary>
    /// <param name="start">A room of the first row, whose way in comes from there.</param>
    /// <param name="goal">A room of the last row with a way out behind it; null for a maze with one end.</param>
    public static Maze? Dig(MazeShape shape, int start, int? goal, int seed, int tries = 24)
    {
        Maze? best = null;
        int most = 0;
        for (int i = 0; i < tries; i++)
        {
            var random = new Random(unchecked(seed * 31 + i));
            var maze = new Maze(shape, start);
            maze.Grow(goal, random);
            var steps = maze.StepsFrom(start);
            maze.Goal = goal ?? maze.Rooms.MaxBy(r => steps[r]);
            maze.Steps = steps[maze.Goal];
            int worth = maze.Steps * (1 + maze.Forks);
            if (maze.Steps > 0 && worth > most) (best, most) = (maze, worth);
        }
        return best;
    }

    private void Grow(int? goal, Random random)
    {
        const float straightOn = 0.75f;
        var open = new List<int> { Start };
        _dug[Start] = true;
        while (open.Count > 0)
        {
            // Mostly on from the last room, which makes long winding ways; sometimes from an older one.
            int at = random.NextSingle() < straightOn ? open.Count - 1 : random.Next(open.Count), room = open[at];
            var (to, direction) = Pick(room, goal, random, dug: false);
            if (to < 0)
            {
                open.RemoveAt(at);
                continue;
            }
            Join(room, to, direction);
            _dug[to] = true;
            open.Add(to);
        }
        foreach (int room in Rooms.ToArray())
            if (random.NextSingle() < Shape.Loops && Pick(room, goal, random, dug: true) is var (to, direction) && to >= 0) Join(room, to, direction);

        var drops = new List<int>();
        int below = Shape.Columns * Shape.Rows;
        foreach (int room in Rooms)
            // Nobody falls through two levels, nor out of the room one comes in at.
            if (room >= below && _dug[room - below] && room != Start && room != goal && !drops.Contains(room - below) && random.NextSingle() < Shape.Drops) drops.Add(room);
        Drops = drops;
    }

    private void Join(int from, int to, int direction)
    {
        _next[from].Add((to, direction));
        _next[to].Add((from, direction + 2 & 3));
    }

    // A room a corridor can be dug to; -1 when there is none.
    private (int To, int Direction) Pick(int room, int? goal, Random random, bool dug)
    {
        var (column, row, level) = Shape.At(room);
        var found = (To: -1, Direction: 0);
        float sum = 0;
        for (int d = 0; d < 4; d++)
            for (int up = -1; up <= 1; up++)
            {
                var (toColumn, toRow, toLevel) = (column + Directions[d].Column, row + Directions[d].Row, level + up);
                if (toColumn < 0 || toColumn >= Shape.Columns || toRow < 0 || toRow >= Shape.Rows || toLevel < 0 || toLevel >= Shape.Levels) continue;
                int to = Shape.Room(toColumn, toRow, toLevel);
                if (_dug[to] != dug || !IsFree(room, d, goal) || !IsFree(to, d + 2 & 3, goal)) continue;
                // The corridor that would cross it halfway.
                if (up != 0 && _next[Shape.Room(column, row, toLevel)].Any(n => n.To == Shape.Room(toColumn, toRow, level))) continue;
                float weight = up == 0 ? 1 : Shape.Climbs / 2;
                sum += weight;
                if (random.NextSingle() * sum < weight) found = (to, d);
            }
        return found;
    }

    // The ways in and out take the side of their room that lies outside anyway, so only corridors count.
    private bool IsFree(int room, int direction, int? goal) =>
        _next[room].All(n => n.Direction != direction) && !(room == Start && direction == 3) && !(room == goal && direction == 1);

    /// <summary>Corridors from a room to every other, the shortest way; 0 for those out of reach.</summary>
    public int[] StepsFrom(int room)
    {
        var steps = new int[_dug.Length];
        var open = new Queue<int>([room]);
        while (open.TryDequeue(out int at))
            foreach (var (to, _) in _next[at])
                if (to != room && steps[to] == 0)
                {
                    steps[to] = steps[at] + 1;
                    open.Enqueue(to);
                }
        return steps;
    }
}
