using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Rules;

/// <summary>
/// Turns blocks into others over time (<see cref="SlowChange"/>): plants on a field grow, food on a stove gets done. It
/// knows the cells that players changed (<see cref="Notice"/>) and looks at a few of them each tick. Where a chunk is
/// not loaded, time is only counted and the block catches up later. A field turns wet or dry with the water near it.
/// The local game runs this for its own world and a server for everyone. Owner-thread only.
/// </summary>
/// <param name="block">Block of a cell, or null while its chunk is not loaded.</param>
/// <param name="set">Changes a cell; it need not call <see cref="Notice"/>.</param>
public sealed class SlowChanges(BlockRegistry registry, Func<int, int, int, ushort?> block, Action<int, int, int, ushort> set)
{
    /// <summary>How far water reaches a field, in blocks to each side, at its height or one above.</summary>
    public const int WaterReach = 4;
    /// <summary>How far bees fly to plants, in blocks to each side, up to one block up or down.</summary>
    public const int BeeReach = 4;
    /// <summary>Seconds between two looks at a cell, when there are not too many of them.</summary>
    public const double LookSeconds = 1;
    /// <summary>Most cells looked at in one tick.</summary>
    public const int LooksPerTick = 64;

    // Progress: seconds the block has been changing, at pace 1. Seen: when that was counted.
    private sealed class Entry { public double Progress, Seen; public bool Fresh = true; public float Help = 1; }

    private readonly Dictionary<(int X, int Y, int Z), Entry> _entries = new();
    // Every known cell once, the longest not looked at first; forgotten cells drop out when their turn comes.
    private readonly Queue<(int X, int Y, int Z)> _round = new();
    private readonly HashSet<(int X, int Y, int Z)> _queued = [];
    private readonly ushort _water = registry.GetRoleBlock(BlockRoles.Water);
    private double _now, _sinceLook = LookSeconds;
    private int _left;

    /// <summary>Cells whose block changes by itself.</summary>
    public int Count => _entries.Count;

    /// <summary>Raised after a block turned into another one.</summary>
    public event Action<int, int, int, ushort>? Changed;

    /// <summary>Someone changed a cell: what stood there before no longer counts.</summary>
    public void Notice(int x, int y, int z, ushort placed)
    {
        var cell = Cell(x, y, z);
        if (registry.SlowChangeOf(placed) == null) { _entries.Remove(cell); return; }
        Know(cell, new Entry { Seen = _now });
    }

    private void Know((int X, int Y, int Z) cell, Entry entry)
    {
        _entries[cell] = entry;
        if (_queued.Add(cell)) _round.Enqueue(cell);
    }

    /// <summary>Advances the time; returns how many cells changed.</summary>
    public int Tick(double seconds)
    {
        if (seconds <= 0) return 0;
        _now += seconds;
        if ((_sinceLook += seconds) >= LookSeconds && _left <= 0)
        {
            _sinceLook = 0;
            _left = _round.Count;
        }
        int changed = 0;
        for (int looks = Math.Min(_left, LooksPerTick); looks > 0; looks--)
        {
            _left--;
            var cell = _round.Dequeue();
            if (_entries.TryGetValue(cell, out var entry)) changed += Look(cell, entry);
            if (_entries.ContainsKey(cell)) _round.Enqueue(cell);
            else _queued.Remove(cell);
        }
        return changed;
    }

    private int Look((int X, int Y, int Z) cell, Entry entry)
    {
        var (x, y, z) = cell;
        if (block(x, y, z) is not { } id || block(x, y - 1, z) is not { } ground) return 0;
        int changed = 0;
        if (entry.Fresh)
        {
            changed += Water(x, y - 1, z, ref ground);
            entry.Help = Pollination(x, y, z, id);
        }
        entry.Fresh = false;
        double waited = _now - entry.Seen;
        entry.Seen = _now;
        bool started = false;
        while (true)
        {
            if (registry.SlowChangeOf(id) is not { } change)
            {
                _entries.Remove(cell);
                break;
            }
            if (!registry.HasTag(ground, change.Over) || !started && change.Near is { } tag && !Around(x, y, z, near => registry.HasTag(near, tag))) break;
            if (!started) entry.Progress += waited * registry.GetPace(ground) * entry.Help;
            started = true;
            double needed = change.Seconds * Share(x, z, id);
            if (entry.Progress < needed) break;
            entry.Progress -= needed;
            id = change.Into;
            set(x, y, z, id);
            Changed?.Invoke(x, y, z, id);
            changed += 1 + Water(x, y - 1, z, ref ground);
            entry.Help = Pollination(x, y, z, id);
        }
        return changed;
    }

    // Plants of one field do not all grow at once: 0.75 to 1.25 of the time, always the same for a cell and block.
    private static double Share(int x, int z, ushort id)
    {
        uint h = (uint)(x * 73856093 ^ z * 19349663 ^ id * 83492791);
        h = (h ^ h >> 15) * 2246822519u;
        return 0.75 + (h >> 16) / 65536.0 * 0.5;
    }

    private int Water(int x, int y, int z, ref ushort ground)
    {
        if (registry.MoistureOf(ground) is not var (dry, wet)) return 0;
        ushort right = WaterNear(x, y, z) ? wet : dry;
        if (right == ground) return 0;
        set(x, y, z, ground = right);
        return 1;
    }

    // Looked at when something is sown and at every new stage, like the water.
    private float Pollination(int x, int y, int z, ushort id)
    {
        float best = 1;
        if (registry.SeedOf(id) != 0) Around(x, y, z, near => { best = Math.Max(best, registry.GetPollination(near)); return false; });
        return best;
    }

    private bool Around(int x, int y, int z, Func<ushort, bool> found)
    {
        for (int dx = -BeeReach; dx <= BeeReach; dx++)
        for (int dz = -BeeReach; dz <= BeeReach; dz++)
        for (int dy = -1; dy <= 1; dy++)
            if (block(x + dx, y + dy, z + dz) is { } near && found(near)) return true;
        return false;
    }

    private bool WaterNear(int x, int y, int z)
    {
        if (_water == 0) return false;
        for (int dx = -WaterReach; dx <= WaterReach; dx++)
        for (int dz = -WaterReach; dz <= WaterReach; dz++)
        for (int dy = 0; dy <= 1; dy++)
            if (block(x + dx, y + dy, z + dz) == _water) return true;
        return false;
    }

    /// <summary>The cells and how far they are, for saving: seconds of progress, and seconds nobody has counted yet because the chunk was not loaded.</summary>
    public IEnumerable<(int X, int Y, int Z, double Progress, double Waited)> Known =>
        _entries.Select(e => (e.Key.X, e.Key.Y, e.Key.Z, e.Value.Progress, _now - e.Value.Seen));

    /// <summary>Takes back a cell from before the world was closed. Without a block that changes there, it is forgotten at the first look.</summary>
    public void Restore(int x, int y, int z, double progress, double waited) =>
        Know(Cell(x, y, z), new Entry { Progress = Math.Max(0, progress), Seen = _now - Math.Max(0, waited) });

    private static (int, int, int) Cell(int x, int y, int z) => (WorldWrap.Block(x), y, WorldWrap.Block(z));
}
