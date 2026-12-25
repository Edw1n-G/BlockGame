using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Vegetation.Growth;

/// <summary>
/// Everything that was done to the trees of a world. Only trees someone touched are in here; all others follow from
/// the world's seed and its time (<see cref="TreeLife"/>). A single-player game, a server and its clients keep one each
/// and get the same trees from it. Owner-thread only.
/// </summary>
public sealed class TreeHistory
{
    /// <summary>Changes kept per tree; the oldest go first, so what was cut then is back.</summary>
    public const int MaxPerTree = 64;
    /// <summary>Changes kept in all; further ones are refused.</summary>
    public const int MaxChanges = 200_000;
    /// <summary>The same cut twice within these seconds is one cut that two players made.</summary>
    public const double SameMoment = 5;

    private readonly Dictionary<(int X, int Y, int Z), List<TreeChange>> _trees = [];

    /// <summary>Changes kept now.</summary>
    public int Count { get; private set; }

    /// <summary>Every kept change, those of one tree oldest first. Applied to an empty history they give this one.</summary>
    public IEnumerable<TreeChange> Changes => _trees.Values.SelectMany(changes => changes);

    /// <summary>What was done to the tree in this cell, oldest first; empty for an untouched one.</summary>
    public IReadOnlyList<TreeChange> ChangesAt(int x, int y, int z) => _trees.TryGetValue(PlaceOf(x, y, z), out var changes) ? changes : [];

    /// <summary>
    /// Keeps a change and returns it as it was kept: a tree's changes stay in order, so one from before the last gets the
    /// last one's time. Null when it is broken, already happened, or there is no room.
    /// </summary>
    public TreeChange? Apply(TreeChange change)
    {
        if (!change.IsValid) return null;
        var place = PlaceOf(change.X, change.Y, change.Z);
        change = change with { X = place.X, Z = place.Z };
        if (!_trees.TryGetValue(place, out var changes))
        {
            if (Count >= MaxChanges) return null;
            _trees[place] = changes = [];
        }
        else
        {
            change = change with { Time = Math.Max(change.Time, changes[^1].Time) };
            if (!Matters(change, changes)) return null;
            // Planting and digging out end whatever was here before.
            if (change.Kind is TreeChangeKind.Plant or TreeChangeKind.Remove)
            {
                Count -= changes.Count;
                changes.Clear();
            }
            else if (changes.Count >= MaxPerTree)
            {
                // The planting stays: without it there is no tree.
                changes.RemoveAt(changes[0].Kind == TreeChangeKind.Plant ? 1 : 0);
                Count--;
            }
            else if (Count >= MaxChanges) return null;
        }
        changes.Add(change);
        Count++;
        return change;
    }

    private static bool Matters(in TreeChange change, List<TreeChange> before)
    {
        bool gone = before[0].Kind == TreeChangeKind.Remove;
        switch (change.Kind)
        {
            case TreeChangeKind.Plant:
                var last = before[^1];
                return last.Kind != TreeChangeKind.Plant || last.Value != change.Value || change.Time - last.Time > SameMoment;
            case TreeChangeKind.Remove:
                return !gone;
            case TreeChangeKind.Roof:
                float roof = 0;
                foreach (var b in before) if (b.Kind == TreeChangeKind.Roof) roof = b.Height;
                return !gone && roof != change.Height;
            default:
                foreach (var b in before)
                    // A trunk can be cut again further down.
                    if (b.Kind == TreeChangeKind.Cut && b.Value == change.Value && change.Time - b.Time <= SameMoment && (b.Value != 0 || b.Height <= change.Height)) return false;
                return !gone;
        }
    }

    /// <summary>The life of the tree in a cell, or null when none grows there.</summary>
    /// <param name="wild">The tree the world started with in this cell, if any.</param>
    /// <param name="planted">The tree a sapling planted in a cell with a roll becomes.</param>
    public TreeLife? LifeAt(int x, int y, int z, GeneratedPlant? wild, Func<int, int, int, uint, GeneratedPlant?> planted)
    {
        var changes = ChangesAt(x, y, z);
        if (changes is [{ Kind: TreeChangeKind.Remove }, ..]) return null;
        if (changes is [{ Kind: TreeChangeKind.Plant } sown, ..])
            return planted(sown.X, sown.Y, sown.Z, sown.Value) is { Species.Growth: not null } sapling ? TreeLife.Planted(sapling, sown.Time) : null;
        return wild is { Species.Growth: not null } plant ? TreeLife.Wild(plant) : null;
    }

    private static (int X, int Y, int Z) PlaceOf(int x, int y, int z) => (WorldWrap.Block(x), y, WorldWrap.Block(z));
}
