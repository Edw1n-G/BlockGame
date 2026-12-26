namespace EdwinCraft.Core.Player;

/// <summary>What lies in one inventory slot: a block or tool by ID and how many of it. The default value is an empty slot.</summary>
public readonly record struct ItemStack(ushort Item, int Count)
{
    public bool IsEmpty => Item == 0 || Count <= 0;
}

/// <summary>A stack in player.json, by name so it survives ID changes between versions.</summary>
public sealed record SavedStack(int Slot, string Item, int Count);

/// <summary>
/// What the player carries (or a chest holds), in slots. There are at most <see cref="MaxCount"/> of an
/// item, in one stack or split into several, so counts by block ID are all that crafting, chests and building need; the
/// slots say where the player keeps it.
/// The player's first <see cref="HotbarSlots"/> slots are the number-key bar while walking, the rest is the backpack.
/// It never runs out of slots: when all are taken, a row is added, and it goes away again once it is empty.
/// </summary>
public sealed class Inventory
{
    public const int MaxCount = 999;
    public const int HotbarSlots = Hotbar.SlotCount;
    /// <summary>Slots per row, on the bar and in the backpack.</summary>
    public const int RowSlots = HotbarSlots;
    /// <summary>Slots a player always has: the bar and three rows of backpack.</summary>
    public const int PlayerSlots = HotbarSlots + 3 * RowSlots;

    private readonly int _minSlots;
    private readonly Func<ushort, bool> _fitsBar;
    private readonly List<ItemStack> _slots;
    // Saved items nobody knows any more, because their mod is gone: out of sight, but saved again, so they come back with it.
    private readonly List<SavedStack> _lost = [];

    /// <summary>An inventory without a fixed place for anything, as in a chest.</summary>
    public Inventory() : this(0, null) { }

    private Inventory(int minSlots, Func<ushort, bool>? fitsBar)
    {
        _minSlots = minSlots;
        _fitsBar = fitsBar ?? (_ => true);
        _slots = [.. new ItemStack[minSlots]];
    }

    /// <summary>A player's inventory. <paramref name="fitsBar"/> says what may lie on the bar (tools may not: they work from the backpack).</summary>
    public static Inventory ForPlayer(Func<ushort, bool>? fitsBar = null) => new(PlayerSlots, fitsBar);

    /// <summary>All slots in order, empty ones included.</summary>
    public IReadOnlyList<ItemStack> Slots => _slots;

    /// <summary>The first slot with an item, or -1.</summary>
    public int SlotOf(ushort blockId) => blockId == 0 ? -1 : _slots.FindIndex(stack => stack.Item == blockId);

    /// <summary>How many of an item there are, in all its stacks.</summary>
    public int Count(ushort blockId)
    {
        int count = 0;
        if (blockId != 0)
            foreach (var stack in _slots)
                if (stack.Item == blockId) count += stack.Count;
        return count;
    }

    /// <summary>
    /// Adds blocks (air and non-positive amounts are ignored); returns the new count. They go into
    /// <paramref name="preferred"/> when they can lie there, else onto a stack of the same item, else into the first empty slot.
    /// </summary>
    public int Add(ushort blockId, int amount = 1, int? preferred = null)
    {
        int had = Count(blockId);
        // Compared this way round so that no amount can overflow.
        if (blockId == 0 || (amount = Math.Min(amount, MaxCount - had)) <= 0) return had;
        int slot = preferred is { } wanted && Fits(blockId, wanted) && (_slots[wanted].IsEmpty || _slots[wanted].Item == blockId) ? wanted : SlotOf(blockId);
        if (slot < 0) slot = FirstEmpty(blockId, 0);
        _slots[slot] = new ItemStack(blockId, _slots[slot].Count + amount);
        return had + amount;
    }

    /// <summary>
    /// Uses up <paramref name="amount"/> blocks at once; false (and nothing changes) when fewer are left. They come from
    /// <paramref name="preferred"/> as far as it has them, then from the last stacks, so the bar keeps its own longest.
    /// </summary>
    public bool TryTake(ushort blockId, int amount = 1, int? preferred = null)
    {
        if (amount <= 0) return true;
        if (Count(blockId) < amount) return false;
        if (preferred is { } first && first >= 0 && first < _slots.Count) TakeFrom(first);
        for (int slot = _slots.Count - 1; slot >= 0 && amount > 0; slot--) TakeFrom(slot);
        Trim();
        return true;

        void TakeFrom(int slot)
        {
            var stack = _slots[slot];
            if (stack.Item != blockId) return;
            int taken = Math.Min(amount, stack.Count);
            amount -= taken;
            _slots[slot] = taken == stack.Count ? default : stack with { Count = stack.Count - taken };
        }
    }

    /// <summary>Whether <paramref name="blockId"/> may lie in a slot; an empty hand fits everywhere.</summary>
    public bool Fits(ushort blockId, int slot) => slot >= 0 && slot < _slots.Count && (blockId == 0 || !IsBar(slot) || _fitsBar(blockId));

    /// <summary>Puts what is in one slot into another; what was there comes back. False (and nothing changes) when one of them does not fit.</summary>
    public bool Swap(int from, int to)
    {
        if (from < 0 || from >= _slots.Count || !Fits(_slots[from].Item, to) || !Fits(_slots[to].Item, from)) return false;
        (_slots[from], _slots[to]) = (_slots[to], _slots[from]);
        Trim();
        return true;
    }

    /// <summary>
    /// Moves part of a stack onto an empty slot or a stack of the same item. A whole stack can also change places with
    /// another item. False (and nothing changes) when it cannot go there.
    /// </summary>
    public bool Move(int from, int to, int amount)
    {
        if (from == to || from < 0 || from >= _slots.Count || to < 0 || to >= _slots.Count || amount <= 0) return false;
        var (source, target) = (_slots[from], _slots[to]);
        if (source.IsEmpty) return false;
        amount = Math.Min(amount, source.Count);
        if (!target.IsEmpty && target.Item != source.Item) return amount == source.Count && Swap(from, to);
        if (!Fits(source.Item, to)) return false;
        _slots[to] = new ItemStack(source.Item, target.Count + amount);
        _slots[from] = amount == source.Count ? default : source with { Count = source.Count - amount };
        Trim();
        return true;
    }

    /// <summary>Moves a stack from the bar into the backpack or back, onto a stack of the same item or into the first empty slot; false when it cannot go there.</summary>
    public bool SendAcross(int from)
    {
        if (from < 0 || from >= _slots.Count || _slots[from].IsEmpty) return false;
        ushort item = _slots[from].Item;
        bool down = !IsBar(from);
        int start = down ? 0 : HotbarSlots, count = down ? Math.Min(HotbarSlots, _minSlots) : _slots.Count - HotbarSlots;
        int to = _slots.FindIndex(start, count, stack => stack.Item == item);
        if (to < 0) to = down ? _slots.FindIndex(start, count, stack => stack.IsEmpty) : FirstEmpty(item, HotbarSlots);
        return Move(from, to, _slots[from].Count);
    }

    /// <summary>Puts the backpack in the order of the block IDs without gaps, one stack per item. The bar stays as it is.</summary>
    public void SortBackpack()
    {
        var sorted = _slots.Skip(HotbarSlots).Where(stack => !stack.IsEmpty).GroupBy(stack => stack.Item).OrderBy(item => item.Key)
            .Select(item => new ItemStack(item.Key, item.Sum(stack => stack.Count))).ToList();
        for (int slot = HotbarSlots; slot < _slots.Count; slot++) _slots[slot] = sorted.ElementAtOrDefault(slot - HotbarSlots);
        Trim();
    }

    /// <summary>Everything carried, each item once with its count, in the order of the block IDs; a copy.</summary>
    public IReadOnlyList<(ushort Block, int Count)> Items =>
        [.. _slots.Where(stack => !stack.IsEmpty).GroupBy(stack => stack.Item).OrderBy(item => item.Key).Select(item => (item.Key, item.Sum(stack => stack.Count)))];

    public void Clear()
    {
        _slots.Clear();
        _slots.AddRange(new ItemStack[_minSlots]);
        _lost.Clear();
    }

    /// <summary>Makes the counts these, and leaves what stays in its slot, so nothing jumps around in an open chest.</summary>
    public void SetCounts(IReadOnlyList<(ushort Block, int Count)> counts)
    {
        foreach (var (block, had) in Items)
            TryTake(block, had - Math.Clamp(counts.FirstOrDefault(c => c.Block == block).Count, 0, had));
        foreach (var (block, count) in counts) Add(block, count - Count(block));
    }

    /// <summary>Counts by block name for saving; names survive block ID changes between versions.</summary>
    public Dictionary<string, int> ToNames(Func<ushort, string?> nameOf)
    {
        var result = new Dictionary<string, int>();
        foreach (var (id, count) in Items)
            if (nameOf(id) is { } name) result[name] = count;
        foreach (var stack in _lost) result[stack.Item] = result.GetValueOrDefault(stack.Item) + stack.Count;
        return result;
    }

    /// <summary>Replaces the contents from saved names; bad counts are skipped, unknown names kept for the next save.</summary>
    /// <param name="bar">What lay on the bar, slot by slot, in a save from before the inventory had slots; null for none.</param>
    public void LoadNames(IReadOnlyDictionary<string, int>? counts, Func<string, ushort?> idOf, IReadOnlyList<string?>? bar = null)
    {
        Clear();
        if (counts == null) return;
        for (int slot = 0; slot < bar?.Count && slot < Math.Min(HotbarSlots, _minSlots); slot++)
            if (bar[slot] is { } name && counts.TryGetValue(name, out int count) && idOf(name) is { } id && SlotOf(id) < 0) Put(slot, id, count);
        foreach (var (name, count) in counts)
        {
            if (idOf(name) is not { } id) Lose(new SavedStack(0, name, count));
            else if (SlotOf(id) < 0) Add(id, count);
        }
    }

    /// <summary>All stacks with their slots, for saving.</summary>
    public List<SavedStack> ToStacks(Func<ushort, string?> nameOf)
    {
        var result = new List<SavedStack>();
        for (int slot = 0; slot < _slots.Count; slot++)
            if (!_slots[slot].IsEmpty && nameOf(_slots[slot].Item) is { } name) result.Add(new SavedStack(slot, name, _slots[slot].Count));
        result.AddRange(_lost);
        return result;
    }

    /// <summary>
    /// Replaces the contents from saved stacks. Bad counts are skipped, unknown names kept for the next save; a stack whose slot is taken or
    /// does not exist goes into the first empty one.
    /// </summary>
    public void LoadStacks(IEnumerable<SavedStack?> stacks, Func<string, ushort?> idOf)
    {
        Clear();
        var homeless = new List<(ushort Item, int Count)>();
        foreach (var stack in stacks)
        {
            if (stack?.Item is not { } name) continue;
            if (idOf(name) is not { } id) { Lose(stack); continue; }
            if (!Put(stack.Slot, id, stack.Count)) homeless.Add((id, stack.Count));
        }
        foreach (var (item, count) in homeless) Add(item, count);
    }

    private void Lose(SavedStack stack)
    {
        if (stack.Count is > 0 and <= MaxCount && stack.Item.Length > 0) _lost.Add(stack);
    }

    private bool Put(int slot, ushort item, int count)
    {
        count = Math.Min(count, MaxCount - Count(item));
        if (item == 0 || count <= 0 || !Fits(item, slot) || !_slots[slot].IsEmpty) return false;
        _slots[slot] = new ItemStack(item, count);
        return true;
    }

    private bool IsBar(int slot) => _minSlots > 0 && slot < HotbarSlots;

    private int FirstEmpty(ushort item, int start)
    {
        for (int slot = start; slot < _slots.Count; slot++)
            if (_slots[slot].IsEmpty && Fits(item, slot)) return slot;
        int added = _slots.Count;
        _slots.AddRange(new ItemStack[RowSlots]);
        return added;
    }

    // Drops added rows that are empty again.
    private void Trim()
    {
        while (_slots.Count > _minSlots && _slots.FindLastIndex(stack => !stack.IsEmpty) < _slots.Count - RowSlots)
            _slots.RemoveRange(_slots.Count - RowSlots, RowSlots);
    }
}
