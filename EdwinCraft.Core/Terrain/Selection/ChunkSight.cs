using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>
/// Finds the chunks that can be seen from where the player is, whichever way they look: a flood fill from the player's
/// cell through the cells one can look into. Everything seen from a place lies on a straight line from it, so the flood
/// only ever takes steps that lead away from the player. That keeps it out of the many caves that hang together with the
/// surface somewhere, and lets one pass from near to far do. A chunk the flood touches is wanted together with the ring of
/// 26 chunks around it: its mesh needs them, and they are there already when the player moves on.
/// <para>
/// Only chunks that were admitted take part. Blocks of a chunk are known once it is loaded, so the flood goes on with every
/// <see cref="Open"/>. It never misses anything visible, but may touch more. Not thread-safe; knows nothing of loading,
/// which is up to <see cref="VisibleChunkLoader"/>.
/// </para>
/// </summary>
internal sealed class ChunkSight
{
    /// <summary>
    /// How many blocks around the player's chunk count as places to look from: the third-person camera is up to 4 blocks
    /// behind the eyes.
    /// </summary>
    public const int EyeMargin = 4;
    private const int Rows = 256;

    private sealed class Chunk(ChunkCoord coord)
    {
        public readonly ChunkCoord Coord = coord;
        /// <summary>Cells one can look into, a row of 16 along z for each x * 16 + y; null until the chunk is loaded.</summary>
        public ushort[]? Open;
        /// <summary>
        /// Cells opened before <see cref="Open"/> was told. A chunk can be edited as soon as it is loaded, a moment before the
        /// news of it gets here, which then knows nothing of the edit.
        /// </summary>
        public ushort[]? OpenedEarly;
        /// <summary>Those the flood reached; null for none.</summary>
        public ushort[]? Reached;
        public bool Touched, Wanted, Waiting;
        /// <summary>Whether all admitted chunks around it are wanted, so that touching it again needs no look at them.</summary>
        public bool RingWanted;
    }

    /// <summary>
    /// Which steps along one axis lead away from the player within a chunk: up into cells from <see cref="UpFrom"/> on, and
    /// down into cells up to <see cref="DownTo"/>. Around the player it is both.
    /// </summary>
    private readonly record struct Steps(int UpFrom, int DownTo)
    {
        /// <param name="delta">Chunks from the player's to this one along the axis.</param>
        public static Steps At(int delta)
        {
            int first = delta * 16;
            return new(Math.Clamp(1 - EyeMargin - first, 0, 16), Math.Clamp(14 + EyeMargin - first, -1, 15));
        }

        /// <summary>Whether the flood may enter from the chunk below or above on the axis.</summary>
        public bool EntersUp => UpFrom == 0;
        public bool EntersDown => DownTo == 15;
        public bool IsOneWay => UpFrom == 0 && DownTo < 0 || UpFrom == 16 && DownTo == 15;
        public bool IsUp(int cell) => cell >= UpFrom;
        public bool IsDown(int cell) => cell <= DownTo;
    }

    private const ulong Spread = 0x9E3779B97F4A7C15;

    // By KeyOf, which is a good deal faster than hashing coordinates; the flood looks up some 40 chunks for each it enters.
    private readonly Dictionary<ulong, Chunk> _chunks = [];
    private readonly PriorityQueue<Chunk, int> _waiting = new();
    private readonly List<ChunkCoord> _wanted = [];
    // Shared by all chunks of only air and only rock; never written to.
    private readonly ushort[] _all = new ushort[Rows], _none = new ushort[Rows];
    private readonly ushort[] _work = new ushort[Rows];
    private ChunkCoord _eyeChunk;
    private int _eyeCell;
    private bool _hasEye;

    public ChunkSight() => Array.Fill(_all, ushort.MaxValue);

    /// <summary>The cells of a chunk that can be looked into, for <see cref="Open"/>.</summary>
    /// <param name="blocks">The blocks of the chunk; null for air.</param>
    /// <param name="seeThrough">By block ID; air always is.</param>
    public static ushort[]? OpenCells(ushort[]? blocks, bool[] seeThrough)
    {
        if (blocks is null) return null;
        var open = new ushort[Rows];
        for (int i = 0; i < blocks.Length;)
        {
            ushort block = blocks[i];
            // Blocks of a kind lie together, mostly many of them.
            int run = blocks.AsSpan(i).IndexOfAnyExcept(block), end = run < 0 ? blocks.Length : i + run;
            if (block != 0 && (block >= seeThrough.Length || !seeThrough[block])) { i = end; continue; }
            while (i < end)
            {
                int first = i & 15, count = Math.Min(16 - first, end - i);
                open[i >> 4] |= (ushort)((1 << count) - 1 << first);
                i += count;
            }
        }
        return open;
    }

    /// <summary>Lets a chunk take part, that is, it may be wanted from now on.</summary>
    public void Admit(ChunkCoord coord)
    {
        if (_chunks.ContainsKey(KeyOf(coord))) return;
        var chunk = _chunks[KeyOf(coord)] = new(coord);
        if (_hasEye && coord == _eyeChunk) { Touch(chunk); return; }
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
            if (Find(coord, dx, dy, dz) is not { } near) continue;
            else if (near.Touched) Want(chunk);
            else near.RingWanted = false;
        for (int side = 0; side < 6; side++)
        {
            var (axis, up) = (side >> 1, (side & 1) == 0);
            var neighbor = Find(coord, axis == 0 ? up ? -1 : 1 : 0, axis == 1 ? up ? -1 : 1 : 0, axis == 2 ? up ? -1 : 1 : 0);
            if (neighbor?.Reached is { } cells && Leaves(cells, axis, up) && Enters(coord, axis, up)) Touch(chunk);
        }
    }

    /// <summary>Whether the chunk was admitted and not removed since.</summary>
    public bool Has(ChunkCoord coord) => _chunks.ContainsKey(KeyOf(coord));

    /// <summary>Forgets a chunk and what it was made of.</summary>
    public void Remove(ChunkCoord coord) => _chunks.Remove(KeyOf(coord));

    /// <summary>Tells what a chunk is made of once it is loaded; null for nothing but air. Keeps the cells.</summary>
    public void Open(ChunkCoord coord, ushort[]? cells)
    {
        if (!_chunks.TryGetValue(KeyOf(coord), out var chunk)) return;
        if (chunk.OpenedEarly is { } early && cells != null)
            for (int row = 0; row < Rows; row++) cells[row] |= early[row];
        chunk.OpenedEarly = null;
        chunk.Open = cells is null || cells.AsSpan().SequenceEqual(_all) ? _all : cells.AsSpan().SequenceEqual(_none) ? _none : cells;
        chunk.Reached = null;
        if (chunk.Touched) Enqueue(chunk);
    }

    /// <summary>
    /// Tells that a block became one to look through, such as one dug away. One that closes a view needs no notice: what
    /// was behind it is loaded.
    /// </summary>
    public void OpenCell(ChunkCoord coord, int index)
    {
        if (!_chunks.TryGetValue(KeyOf(coord), out var chunk)) return;
        int row = index >> 4, bit = 1 << (index & 15);
        if (chunk.Open is not { } open)
        {
            (chunk.OpenedEarly ??= new ushort[Rows])[row] |= (ushort)bit;
            return;
        }
        if ((open[row] & bit) != 0) return;
        if (ReferenceEquals(open, _none)) chunk.Open = open = new ushort[Rows];
        open[row] |= (ushort)bit;
        if (chunk.Touched) Enqueue(chunk);
    }

    /// <summary>
    /// Moves the player's eyes to a cell of a chunk (<see cref="ChunkData.ToIndex"/>). Starts over when they are in another
    /// chunk, or in a place of the same one that the flood did not get to.
    /// </summary>
    public void LookFrom(ChunkCoord coord, int cell)
    {
        bool same = _hasEye && coord == _eyeChunk;
        _eyeCell = cell;
        if (same && (!_chunks.TryGetValue(KeyOf(coord), out var chunk) || chunk.Open is not { } open || !Holds(open, cell) ||
                     chunk.Reached is { } reached && Holds(reached, cell))) return;
        (_eyeChunk, _hasEye) = (coord, true);
        _waiting.Clear();
        foreach (var each in _chunks.Values)
        {
            each.Reached = null;
            each.Touched = each.Waiting = false;
        }
        if (_chunks.TryGetValue(KeyOf(coord), out var start)) Touch(start);
    }

    /// <summary>
    /// Lets the flood go on until it has to wait for chunks, and returns the chunks that are wanted now and were not
    /// before. The list is good until the next call.
    /// </summary>
    public List<ChunkCoord> Advance()
    {
        while (_waiting.TryDequeue(out var chunk, out _))
        {
            // Removed, or left over from before the eyes moved.
            if (!chunk.Waiting || !_chunks.TryGetValue(KeyOf(chunk.Coord), out var current) || !ReferenceEquals(current, chunk)) continue;
            chunk.Waiting = false;
            if (Fill(chunk)) PassOn(chunk);
        }
        var wanted = new List<ChunkCoord>(_wanted);
        _wanted.Clear();
        return wanted;
    }

    private static bool Holds(ushort[] cells, int cell) => (cells[cell >> 4] >> (cell & 15) & 1) != 0;

    // One to one; the factor spreads neighbors over the table.
    private static ulong KeyOf(ChunkCoord coord) => ((ushort)coord.X | (ulong)(ushort)coord.Y << 16 | (ulong)(ushort)coord.Z << 32) * Spread;

    private Chunk? Find(ChunkCoord coord, int dx, int dy, int dz) =>
        _chunks.GetValueOrDefault(KeyOf(new ChunkCoord(coord.X + dx, coord.Y + dy, coord.Z + dz, 0)));

    private int Delta(ChunkCoord coord, int axis) => axis switch
    {
        0 => WorldWrap.ChunkDelta(coord.X - _eyeChunk.X, 0),
        1 => (short)(coord.Y - _eyeChunk.Y),
        _ => WorldWrap.ChunkDelta(coord.Z - _eyeChunk.Z, 0)
    };

    private bool Enters(ChunkCoord coord, int axis, bool up)
    {
        var steps = Steps.At(Delta(coord, axis));
        return up ? steps.EntersUp : steps.EntersDown;
    }

    private void Want(Chunk chunk)
    {
        if (chunk.Wanted) return;
        chunk.Wanted = true;
        _wanted.Add(chunk.Coord);
    }

    private void Touch(Chunk chunk)
    {
        if (!chunk.Touched)
        {
            chunk.Touched = true;
            if (!chunk.RingWanted)
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
                if (Find(chunk.Coord, dx, dy, dz) is { } near) Want(near);
            chunk.RingWanted = true;
        }
        Enqueue(chunk);
    }

    private void Enqueue(Chunk chunk)
    {
        if (chunk.Waiting || chunk.Open is null) return;
        chunk.Waiting = true;
        // Nearer chunks first: then nearly all of them are filled only once.
        _waiting.Enqueue(chunk, Math.Abs(Delta(chunk.Coord, 0)) + Math.Abs(Delta(chunk.Coord, 1)) + Math.Abs(Delta(chunk.Coord, 2)));
    }

    /// <summary>Whether cells at the end of a chunk are reached, so that the flood goes on into the next one.</summary>
    private static bool Leaves(ushort[] cells, int axis, bool up)
    {
        switch (axis)
        {
            case 0: return cells.AsSpan(up ? Rows - 16 : 0, 16).ContainsAnyExcept((ushort)0);
            case 1:
                for (int row = up ? 15 : 0; row < Rows; row += 16) if (cells[row] != 0) return true;
                return false;
            default:
                int bit = up ? 0x8000 : 1;
                foreach (ushort row in cells) if ((row & bit) != 0) return true;
                return false;
        }
    }

    private void PassOn(Chunk chunk)
    {
        for (int side = 0; side < 6; side++)
        {
            var (axis, up) = (side >> 1, (side & 1) == 0);
            int step = up ? 1 : -1;
            if (Find(chunk.Coord, axis == 0 ? step : 0, axis == 1 ? step : 0, axis == 2 ? step : 0) is not { } next ||
                ReferenceEquals(next.Reached, _all) || !Enters(next.Coord, axis, up)) continue;
            if (Leaves(chunk.Reached!, axis, up)) Touch(next);
        }
    }

    /// <summary>Spreads through one chunk from its neighbors' cells and those it has already. False when nothing is new.</summary>
    private bool Fill(Chunk chunk)
    {
        var open = chunk.Open!;
        if (ReferenceEquals(open, _none) || ReferenceEquals(chunk.Reached, _all)) return false;
        var (x, y, z) = (Steps.At(Delta(chunk.Coord, 0)), Steps.At(Delta(chunk.Coord, 1)), Steps.At(Delta(chunk.Coord, 2)));
        var lowX = x.EntersUp ? Find(chunk.Coord, -1, 0, 0)?.Reached : null;
        var highX = x.EntersDown ? Find(chunk.Coord, 1, 0, 0)?.Reached : null;
        var lowY = y.EntersUp ? Find(chunk.Coord, 0, -1, 0)?.Reached : null;
        var highY = y.EntersDown ? Find(chunk.Coord, 0, 1, 0)?.Reached : null;
        var lowZ = z.EntersUp ? Find(chunk.Coord, 0, 0, -1)?.Reached : null;
        var highZ = z.EntersDown ? Find(chunk.Coord, 0, 0, 1)?.Reached : null;

        // Air behind air, by far the most chunks under the sky.
        if (ReferenceEquals(open, _all) && (Full(lowX) || Full(highX) || Full(lowY) || Full(highY) || Full(lowZ) || Full(highZ)))
        {
            chunk.Reached = _all;
            return true;
        }

        var cells = _work;
        if (chunk.Reached is { } before) before.CopyTo(cells, 0); else Array.Clear(cells);
        bool changed = false;
        if (chunk.Coord == _eyeChunk)
        {
            changed = chunk.Reached == null;
            if (Holds(open, _eyeCell)) cells[_eyeCell >> 4] |= (ushort)(1 << (_eyeCell & 15));
            // With the head in a block (flying) there is no telling which side the player will come out.
            else open.CopyTo(cells, 0);
        }

        int upZ = 0xFFFF << z.UpFrom & 0xFFFF, downZ = (1 << z.DownTo + 1) - 1;
        // Away from the player one round is enough; around them, where steps go both ways, it takes more.
        bool forwardX = x.EntersUp, forwardY = y.EntersUp, bothWays = !(x.IsOneWay && y.IsOneWay);
        bool again = true;
        while (again)
        {
            again = false;
            for (int i = 0; i < 16; i++)
            for (int j = 0; j < 16; j++)
            {
                int cx = forwardX ? i : 15 - i, cy = forwardY ? j : 15 - j, row = cx * 16 + cy;
                int free = open[row], old = cells[row], bits = old;
                if (free == 0 || bits == free) continue;
                if (x.IsUp(cx)) bits |= cx > 0 ? cells[row - 16] : lowX?[row + 240] ?? 0;
                if (x.IsDown(cx)) bits |= cx < 15 ? cells[row + 16] : highX?[row - 240] ?? 0;
                if (y.IsUp(cy)) bits |= cy > 0 ? cells[row - 1] : lowY?[row + 15] ?? 0;
                if (y.IsDown(cy)) bits |= cy < 15 ? cells[row + 1] : highY?[row - 15] ?? 0;
                if (lowZ != null) bits |= lowZ[row] >> 15;
                if (highZ != null) bits |= (highZ[row] & 1) << 15;
                bits &= free;
                for (int next; (next = bits | (bits << 1 & upZ | bits >> 1 & downZ) & free) != bits;) bits = next;
                if (bits == old) continue;
                cells[row] = (ushort)bits;
                changed = true;
                again = bothWays;
            }
        }
        if (!changed) return false;
        chunk.Reached = cells.AsSpan().SequenceEqual(_all) ? _all : cells.ToArray();
        return true;
    }

    private bool Full(ushort[]? cells) => ReferenceEquals(cells, _all);
}
