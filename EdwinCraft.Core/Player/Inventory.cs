namespace EdwinCraft.Core.Player;

/// <summary>
/// How many of each block the player carries, by block ID. Used while walking: broken blocks are
/// collected and placing uses one up. Counts are capped at <see cref="MaxCount"/>.
/// </summary>
public sealed class Inventory
{
    public const int MaxCount = 999;

    private readonly Dictionary<ushort, int> _counts = new();

    public int Count(ushort blockId) => _counts.GetValueOrDefault(blockId);

    /// <summary>Adds blocks (air and non-positive amounts are ignored); returns the new count.</summary>
    public int Add(ushort blockId, int amount = 1)
    {
        if (blockId == 0 || amount <= 0) return Count(blockId);
        int count = Math.Min(MaxCount, Count(blockId) + amount);
        _counts[blockId] = count;
        return count;
    }

    /// <summary>Uses up one block; false (and nothing changes) when none is left.</summary>
    public bool TryTake(ushort blockId)
    {
        int count = Count(blockId);
        if (count <= 0) return false;
        if (count == 1) _counts.Remove(blockId);
        else _counts[blockId] = count - 1;
        return true;
    }

    /// <summary>Uses up <paramref name="amount"/> blocks at once; false (and nothing changes) when fewer are left.</summary>
    public bool TryTake(ushort blockId, int amount)
    {
        if (amount <= 0) return true;
        int count = Count(blockId);
        if (count < amount) return false;
        if (count == amount) _counts.Remove(blockId);
        else _counts[blockId] = count - amount;
        return true;
    }

    /// <summary>Everything carried, in the order of the block IDs; a copy.</summary>
    public IReadOnlyList<(ushort Block, int Count)> Items => [.. _counts.OrderBy(c => c.Key).Select(c => (c.Key, c.Value))];

    public void Clear() => _counts.Clear();

    /// <summary>Counts by block name for saving; names survive block ID changes between versions.</summary>
    public Dictionary<string, int> ToNames(Func<ushort, string?> nameOf)
    {
        var result = new Dictionary<string, int>();
        foreach (var (id, count) in _counts)
            if (nameOf(id) is { } name) result[name] = count;
        return result;
    }

    /// <summary>Replaces the contents from saved names; unknown names and bad counts are skipped.</summary>
    public void LoadNames(IReadOnlyDictionary<string, int>? counts, Func<string, ushort?> idOf)
    {
        Clear();
        if (counts == null) return;
        foreach (var (name, count) in counts)
            if (idOf(name) is { } id && id != 0 && count > 0) _counts[id] = Math.Min(MaxCount, count);
    }
}
