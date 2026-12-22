namespace EdwinCraft.Core.Player;

/// <summary>What lies in one inventory slot: a block or tool by ID and how many of it. The default value is an empty slot.</summary>
public readonly record struct ItemStack(ushort Item, int Count)
{
    public bool IsEmpty => Item == 0 || Count <= 0;
}

/// <summary>A stack in player.json, by name so it survives ID changes between versions.</summary>
public sealed record SavedStack(int Slot, string Item, int Count);

/// <summary>
/// What the player carries (or a chest holds), in slots. Every kind of item has one stack of up to <see cref="MaxCount"/>,
/// so counts by block ID are all that crafting, chests and building need; the slots say where the player keeps it.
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

    /// <summary>The slot with an item, or -1.</summary>
    public int SlotOf(ushort blockId) => blockId == 0 ? -1 : _slots.FindIndex(stack => stack.Item == blockId);

    public int Count(ushort blockId) => SlotOf(blockId) is >= 0 and var slot ? _slots[slot].Count : 0;

    /// <summary>
    /// Adds blocks (air and non-positive amounts are ignored); returns the new count. Something new goes into the first
    /// empty slot.
    /// </summary>
    public int Add(ushort blockId, int amount = 1)
    {
        if (blockId == 0 || amount <= 0) return Count(blockId);
        int slot = SlotOf(blockId);
        if (slot < 0) slot = FirstEmpty(blockId, 0);
        // Compared this way round so that no amount can overflow.
        int count = _slots[slot].Count + Math.Min(amount, MaxCount - _slots[slot].Count);
        _slots[slot] = new ItemStack(blockId, count);
        return count;
    }

    /// <summary>Uses up <paramref name="amount"/> blocks at once; false (and nothing changes) when fewer are left.</summary>
    public bool TryTake(ushort blockId, int amount = 1)
    {
        if (amount <= 0) return true;
        int slot = SlotOf(blockId);
        if (slot < 0 || _slots[slot].Count < amount) return false;
        int left = _slots[slot].Count - amount;
        _slots[slot] = left == 0 ? default : new ItemStack(blockId, left);
        if (left == 0) Trim();
        return true;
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

    /// <summary>Moves a stack from the bar into the backpack or back, into the first empty slot; false when it cannot go there.</summary>
    public bool SendAcross(int from)
    {
        if (from < 0 || from >= _slots.Count || _slots[from].IsEmpty) return false;
        ushort item = _slots[from].Item;
        if (IsBar(from)) return Swap(from, FirstEmpty(item, HotbarSlots));
        int free = _slots.FindIndex(0, HotbarSlots, stack => stack.IsEmpty);
        return free >= 0 && Swap(from, free);
    }

    /// <summary>Everything carried, in the order of the block IDs; a copy.</summary>
    public IReadOnlyList<(ushort Block, int Count)> Items =>
        [.. _slots.Where(stack => !stack.IsEmpty).OrderBy(stack => stack.Item).Select(stack => (stack.Item, stack.Count))];

    public void Clear()
    {
        _slots.Clear();
        _slots.AddRange(new ItemStack[_minSlots]);
    }

    /// <summary>Counts by block name for saving; names survive block ID changes between versions.</summary>
    public Dictionary<string, int> ToNames(Func<ushort, string?> nameOf)
    {
        var result = new Dictionary<string, int>();
        foreach (var (id, count) in Items)
            if (nameOf(id) is { } name) result[name] = count;
        return result;
    }

    /// <summary>Replaces the contents from saved names; unknown names and bad counts are skipped.</summary>
    /// <param name="bar">What lay on the bar, slot by slot, in a save from before the inventory had slots; null for none.</param>
    public void LoadNames(IReadOnlyDictionary<string, int>? counts, Func<string, ushort?> idOf, IReadOnlyList<string?>? bar = null)
    {
        Clear();
        if (counts == null) return;
        for (int slot = 0; slot < bar?.Count && slot < Math.Min(HotbarSlots, _minSlots); slot++)
            if (bar[slot] is { } name && counts.TryGetValue(name, out int count) && idOf(name) is { } id) Put(slot, id, count);
        foreach (var (name, count) in counts)
            if (idOf(name) is { } id && SlotOf(id) < 0) Add(id, count);
    }

    /// <summary>All stacks with their slots, for saving.</summary>
    public List<SavedStack> ToStacks(Func<ushort, string?> nameOf)
    {
        var result = new List<SavedStack>();
        for (int slot = 0; slot < _slots.Count; slot++)
            if (!_slots[slot].IsEmpty && nameOf(_slots[slot].Item) is { } name) result.Add(new SavedStack(slot, name, _slots[slot].Count));
        return result;
    }

    /// <summary>
    /// Replaces the contents from saved stacks. Unknown names and bad counts are skipped; a stack whose slot is taken or
    /// does not exist goes into the first empty one.
    /// </summary>
    public void LoadStacks(IEnumerable<SavedStack?> stacks, Func<string, ushort?> idOf)
    {
        Clear();
        var homeless = new List<(ushort Item, int Count)>();
        foreach (var stack in stacks)
        {
            if (stack?.Item is not { } name || idOf(name) is not { } id) continue;
            if (!Put(stack.Slot, id, stack.Count)) homeless.Add((id, stack.Count));
        }
        foreach (var (item, count) in homeless) Add(item, count);
    }

    private bool Put(int slot, ushort item, int count)
    {
        if (item == 0 || count <= 0 || SlotOf(item) >= 0 || !Fits(item, slot) || !_slots[slot].IsEmpty) return false;
        _slots[slot] = new ItemStack(item, Math.Min(MaxCount, count));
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
