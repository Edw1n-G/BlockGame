namespace EdwinCraft.Core.Player;

/// <summary>What lies in one inventory slot: a block or tool by ID and how many of it. The default value is an empty slot.</summary>
public readonly record struct ItemStack(ushort Item, int Count)
{
    public bool IsEmpty => Item == 0 || Count <= 0;
}

/// <summary>A stack in player.json, by name so it survives ID changes between versions.</summary>
public sealed record SavedStack(int Slot, string Item, int Count);

/// <summary>
/// What the player carries or a chest holds: a grid of cells in which an item takes as many as its
/// <see cref="Blocks.ItemShape"/> says. A player also has the bar with the number keys, a hand that holds what the mouse
/// moves, and a place for each kind of tool; there an item of any size takes one place.
/// <para>
/// Everything is addressed by slot. A player's slots are the bar, the cells of the grid row by row, the hand and the
/// equipment places; a chest has only the grid. An item lies in the slot of its upper left cell, and the other
/// cells it covers are empty slots that nothing <see cref="PutAt">fits</see> into.
/// </para>
/// Room is limited: what finds none is passed to <see cref="Overflowed"/>, so that it can fall to the ground.
/// </summary>
public sealed class Inventory
{
    /// <summary>The largest stack any item can have.</summary>
    public const int MaxCount = 999;
    public const int HotbarSlots = Hotbar.SlotCount;
    public const int GridWidth = 12, GridHeight = 5, GridCells = GridWidth * GridHeight;
    /// <summary>The slot of a player's hand.</summary>
    public const int HandSlot = HotbarSlots + GridCells;
    /// <summary>The first equipment place of a player.</summary>
    public const int FirstPlace = HandSlot + 1;

    private const int Free = -1;

    private readonly ItemRules _rules;
    private readonly bool _isPlayer;
    private readonly ItemStack[] _slots;
    // For each cell of the grid the slot of the item that covers it.
    private readonly int[] _cover = new int[GridCells];
    // Saved items nobody knows any more, because their mod is gone: out of sight, but saved again, so they come back with it.
    private readonly List<SavedStack> _lost = [];

    /// <summary>The inventory of a chest: a grid and nothing else.</summary>
    public Inventory(ItemRules? rules = null) : this(rules ?? ItemRules.Plain, false) { }

    private Inventory(ItemRules rules, bool isPlayer)
    {
        _rules = rules;
        _isPlayer = isPlayer;
        _slots = new ItemStack[isPlayer ? FirstPlace + rules.Places.Count : GridCells];
        Array.Fill(_cover, Free);
    }

    public static Inventory ForPlayer(ItemRules? rules = null) => new(rules ?? ItemRules.Plain, true);

    /// <summary>Raised with what had no room.</summary>
    public event Action<ItemStack>? Overflowed;

    /// <summary>All slots in order, empty ones included.</summary>
    public IReadOnlyList<ItemStack> Slots => _slots;

    /// <summary>The slot of the grid's upper left cell.</summary>
    public int GridStart => _isPlayer ? HotbarSlots : 0;

    /// <summary>The names of the equipment places, whose slots start at <see cref="FirstPlace"/>.</summary>
    public IReadOnlyList<string> Places => _isPlayer ? _rules.Places : [];

    /// <summary>What the mouse holds; always empty for a chest.</summary>
    public ItemStack Hand => _isPlayer ? _slots[HandSlot] : default;

    public Blocks.ItemShape ShapeOf(ushort item) => _rules.ShapeOf(item);

    public bool IsGrid(int slot) => slot >= GridStart && slot < GridStart + GridCells;

    /// <summary>The first slot with an item, or -1.</summary>
    public int SlotOf(ushort item) => item == 0 ? -1 : Array.FindIndex(_slots, stack => stack.Item == item);

    /// <summary>How many of an item there are, in all its stacks.</summary>
    public int Count(ushort item)
    {
        int count = 0;
        if (item != 0)
            foreach (var stack in _slots)
                if (stack.Item == item) count += stack.Count;
        return count;
    }

    /// <summary>Whether a tool is worn, so that the player works with it. In an inventory without places for equipment it is enough to have it.</summary>
    public bool Works(ushort item) => PlaceFor(item) is { } place ? _slots[place].Item == item : Count(item) > 0;

    /// <summary>The slot of the equipment place an item belongs to; null for none.</summary>
    public int? PlaceFor(ushort item)
    {
        if (!_isPlayer || item == 0 || _rules.PlaceOf(item) is not { } name) return null;
        for (int i = 0; i < _rules.Places.Count; i++)
            if (_rules.Places[i] == name) return FirstPlace + i;
        return null;
    }

    /// <summary>Everything inside, each item once with its count, in the order of the block IDs; a copy.</summary>
    public IReadOnlyList<(ushort Block, int Count)> Items =>
        [.. _slots.Where(stack => !stack.IsEmpty).GroupBy(stack => stack.Item).OrderBy(item => item.Key).Select(item => (item.Key, item.Sum(stack => stack.Count)))];

    /// <summary>
    /// Adds items (air and non-positive amounts are ignored); returns the new count. They go into <paramref name="preferred"/>
    /// when they can lie there, onto stacks of the same item, into their empty equipment place, onto the bar, then into the
    /// grid. What has no room is <see cref="Overflowed"/>.
    /// </summary>
    public int Add(ushort item, int amount = 1, int? preferred = null)
    {
        int left = item == 0 ? 0 : amount - Fill(item, amount, preferred);
        if (left > 0) Overflowed?.Invoke(new ItemStack(item, left));
        return Count(item);
    }

    /// <summary>Like <see cref="Add"/>, but takes only what has room, and returns how many that were.</summary>
    public int Fill(ushort item, int amount, int? preferred = null) => Fill(item, amount, preferred, bar: true, places: true, grid: true);

    private int Fill(ushort item, int amount, int? preferred, bool bar, bool places, bool grid)
    {
        if (item == 0 || amount <= 0) return 0;
        int left = amount, most = _rules.ShapeOf(item).Stack;
        bool onBar = bar && _isPlayer && _rules.FitsBar(item);
        if (preferred is { } wanted && Fits(item, wanted) && Under(item, wanted) is var under && (under.Count == 0 || _slots[wanted].Item == item)) Pile(wanted);
        for (int slot = 0; slot < _slots.Length && left > 0; slot++)
            if (_slots[slot].Item == item && (IsGrid(slot) ? grid : IsBar(slot) && bar)) Pile(slot);
        if (places && PlaceFor(item) is { } place && _slots[place].IsEmpty) Pile(place);
        for (int slot = 0; onBar && slot < HotbarSlots && left > 0; slot++)
            if (_slots[slot].IsEmpty) Pile(slot);
        while (grid && left > 0 && FreeSpot(item) is { } spot) Pile(spot);
        return amount - left;

        void Pile(int slot)
        {
            int added = Math.Min(left, most - _slots[slot].Count);
            if (added <= 0) return;
            Set(slot, new ItemStack(item, _slots[slot].Count + added));
            left -= added;
        }
    }

    /// <summary>How many more of an item there is room for, up to <paramref name="limit"/>.</summary>
    public int RoomFor(ushort item, int limit = MaxCount)
    {
        // Mostly there is a stack that is not full.
        int most = _rules.ShapeOf(item).Stack;
        for (int slot = GridStart; slot < GridStart + GridCells; slot++)
            if (item != 0 && _slots[slot].Item == item && most - _slots[slot].Count >= limit) return limit;
        return Clone().Fill(item, limit);
    }

    /// <summary>A copy to try something out on; nobody hears of its overflow.</summary>
    public Inventory Clone()
    {
        var copy = new Inventory(_rules, _isPlayer);
        _slots.CopyTo(copy._slots, 0);
        _cover.CopyTo(copy._cover, 0);
        return copy;
    }

    /// <summary>
    /// Uses up <paramref name="amount"/> items at once; false (and nothing changes) when fewer are left. They come from
    /// <paramref name="preferred"/> as far as it has them, then from the grid, the bar, and last from what is worn.
    /// </summary>
    public bool TryTake(ushort item, int amount = 1, int? preferred = null)
    {
        if (amount <= 0) return true;
        if (Count(item) < amount) return false;
        if (preferred is { } first && first >= 0 && first < _slots.Length) TakeFrom(first);
        for (int slot = Math.Min(_slots.Length, FirstPlace) - 1; slot >= 0 && amount > 0; slot--) TakeFrom(slot);
        for (int slot = FirstPlace; slot < _slots.Length && amount > 0; slot++) TakeFrom(slot);
        return true;

        void TakeFrom(int slot)
        {
            if (_slots[slot].Item != item) return;
            int taken = Math.Min(amount, _slots[slot].Count);
            amount -= taken;
            Set(slot, new ItemStack(item, _slots[slot].Count - taken));
        }
    }

    /// <summary>Takes up to <paramref name="amount"/> out of one slot.</summary>
    public ItemStack TakeAt(int slot, int amount)
    {
        if (slot < 0 || slot >= _slots.Length || amount <= 0 || _slots[slot] is not { IsEmpty: false } stack) return default;
        amount = Math.Min(amount, stack.Count);
        Set(slot, stack with { Count = stack.Count - amount });
        return stack with { Count = amount };
    }

    /// <summary>Uses up the tool that is worn. Another one of its kind takes its place, the same if there is one.</summary>
    public bool WearOut(ushort item)
    {
        if (!TryTake(item, 1, PlaceFor(item))) return false;
        if (PlaceFor(item) is not { } place || !_slots[place].IsEmpty) return true;
        int next = Array.FindIndex(_slots, GridStart, GridCells, stack => stack.Item == item);
        if (next < 0) next = Array.FindIndex(_slots, GridStart, GridCells, stack => PlaceFor(stack.Item) == place);
        if (next >= 0) Swap(next, place);
        return true;
    }

    /// <summary>Whether an item may lie in a slot and does not stick out of the grid there, whatever else lies there now.</summary>
    public bool Fits(ushort item, int slot)
    {
        if (item == 0 || slot < 0 || slot >= _slots.Length) return false;
        if (IsBar(slot)) return _rules.FitsBar(item);
        if (!IsGrid(slot)) return PlaceFor(item) == slot;
        var shape = _rules.ShapeOf(item);
        int cell = slot - GridStart;
        return cell % GridWidth + shape.Width <= GridWidth && cell / GridWidth + shape.Height <= GridHeight;
    }

    /// <summary>The slots of all items that an item would cover if it was put into <paramref name="slot"/>, which it must fit into.</summary>
    public IReadOnlyList<int> Under(ushort item, int slot)
    {
        if (!IsGrid(slot)) return _slots[slot].IsEmpty ? [] : [slot];
        var under = new List<int>();
        foreach (int cell in Cells(item, slot))
            if (_cover[cell] != Free && !under.Contains(_cover[cell])) under.Add(_cover[cell]);
        return under;
    }

    /// <summary>The slot of the item that covers a slot, which may be its own; -1 for none.</summary>
    public int Covering(int slot) => slot < 0 || slot >= _slots.Length ? -1 : IsGrid(slot) ? _cover[slot - GridStart] : _slots[slot].IsEmpty ? -1 : slot;

    /// <summary>
    /// Puts a stack into a slot and returns what comes back: nothing, what did not fit onto a stack of the same item, the
    /// one other item that had to make room, or the whole stack when it cannot lie there or would cover several.
    /// </summary>
    public ItemStack PutAt(int slot, ItemStack stack)
    {
        if (stack.IsEmpty || !Fits(stack.Item, slot)) return stack;
        var under = Under(stack.Item, slot);
        if (under.Count > 1) return stack;
        int most = _rules.ShapeOf(stack.Item).Stack;
        if (under.Count == 0) return Pile(slot, 0);
        var there = _slots[under[0]];
        if (there.Item == stack.Item && there.Count < most) return Pile(under[0], there.Count);
        if (stack.Count > most) return stack;
        Set(under[0], default);
        Set(slot, stack);
        return there;

        ItemStack Pile(int onto, int had)
        {
            int added = Math.Min(stack.Count, most - had);
            Set(onto, stack with { Count = had + added });
            return stack.Count == added ? default : stack with { Count = stack.Count - added };
        }
    }

    /// <summary>Takes a stack or a part of it into the empty hand; false when there is nothing or the hand is full.</summary>
    public bool PickUp(int slot, int amount = MaxCount)
    {
        if (!_isPlayer || slot == HandSlot || !Hand.IsEmpty) return false;
        var taken = TakeAt(slot, amount);
        Set(HandSlot, taken);
        return !taken.IsEmpty;
    }

    /// <summary>
    /// Puts what is in the hand, or a part of it, into a slot. Something else that lies there comes into the hand, if all of
    /// the hand was put down. False (and nothing changes) when it cannot go there.
    /// </summary>
    public bool PutDown(int slot, int amount = MaxCount)
    {
        var held = Hand;
        if (held.IsEmpty || slot == HandSlot || !Fits(held.Item, slot)) return false;
        var part = held with { Count = Math.Min(amount, held.Count) };
        if (!CanPutPart(this, held, slot, part.Count)) return false;
        var back = PutAt(slot, part);
        if (back == part) return false;
        int left = held.Count - part.Count;
        Set(HandSlot, left == 0 ? back : held with { Count = left + back.Count });
        return true;
    }

    /// <summary>Whether <paramref name="amount"/> of a held stack may be put somewhere: a part of it cannot change places with another item.</summary>
    public static bool CanPutPart(Inventory into, ItemStack held, int slot, int amount) =>
        amount >= held.Count || into.Fits(held.Item, slot) && into.Under(held.Item, slot).All(under => into._slots[under].Item == held.Item);

    /// <summary>Takes up to <paramref name="amount"/> out of the hand, to give it to someone else.</summary>
    public ItemStack TakeHand(int amount = MaxCount) => _isPlayer ? TakeAt(HandSlot, amount) : default;

    /// <summary>Puts something into the hand, or elsewhere when that holds something else.</summary>
    public void Hold(ushort item, int count)
    {
        if (item == 0 || count <= 0) return;
        if (_isPlayer && (Hand.IsEmpty || Hand.Item == item) && Hand.Count + count <= _rules.ShapeOf(item).Stack) Set(HandSlot, new ItemStack(item, Hand.Count + count));
        else Add(item, count);
    }

    /// <summary>Empties the hand into the rest of the inventory.</summary>
    public void PutAway()
    {
        if (TakeHand() is { IsEmpty: false } held) Add(held.Item, held.Count);
    }

    /// <summary>
    /// Puts what is in one slot into another; what was there goes where the first came from, or anywhere if it does not fit
    /// there. False (and nothing changes) when one of them has no place.
    /// </summary>
    public bool Swap(int from, int to)
    {
        if (from == to || from < 0 || from >= _slots.Length || to < 0 || to >= _slots.Length) return false;
        var (moved, other) = (_slots[from], _slots[to]);
        if (moved.IsEmpty) return false;
        var (slots, cover) = ((ItemStack[])_slots.Clone(), (int[])_cover.Clone());
        Set(from, default);
        Set(to, default);
        if (PutFree(to, moved) && (other.IsEmpty || PutFree(from, other) || Fill(other.Item, other.Count) == other.Count)) return true;
        slots.CopyTo(_slots, 0);
        cover.CopyTo(_cover, 0);
        return false;
    }

    /// <summary>
    /// Sends a stack to where it is used and back: a tool from the grid to its place, in exchange for the one there, anything else to
    /// the bar; from the bar and the places into the grid. False when nothing could move.
    /// </summary>
    public bool SendAcross(int from)
    {
        if (!_isPlayer || from < 0 || from >= _slots.Length || from == HandSlot || _slots[from].IsEmpty) return false;
        if (IsGrid(from) && PlaceFor(_slots[from].Item) is { } place) return Swap(from, place);
        var stack = _slots[from];
        bool up = IsGrid(from);
        Set(from, default);
        int moved = Fill(stack.Item, stack.Count, null, bar: up, places: false, grid: !up);
        if (moved < stack.Count) Set(from, stack with { Count = stack.Count - moved });
        return moved > 0;
    }

    /// <summary>Packs the grid: full stacks, the largest items first. The rest stays as it is. False (and nothing changes) if that would need more room than before.</summary>
    public bool Sort()
    {
        var (slots, cover) = ((ItemStack[])_slots.Clone(), (int[])_cover.Clone());
        var items = slots.Skip(GridStart).Take(GridCells).Where(stack => !stack.IsEmpty).GroupBy(stack => stack.Item)
            .Select(item => (Item: item.Key, Count: item.Sum(stack => stack.Count), Shape: _rules.ShapeOf(item.Key)))
            .OrderByDescending(item => item.Shape.Height).ThenByDescending(item => item.Shape.Width).ThenBy(item => item.Item).ToList();
        Array.Clear(_slots, GridStart, GridCells);
        Array.Fill(_cover, Free);
        if (items.All(item => Fill(item.Item, item.Count, null, bar: false, places: false, grid: true) == item.Count)) return true;
        slots.CopyTo(_slots, 0);
        cover.CopyTo(_cover, 0);
        return false;
    }

    public void Clear()
    {
        Array.Clear(_slots);
        Array.Fill(_cover, Free);
        _lost.Clear();
    }

    /// <summary>Makes the contents exactly these stacks; those that cannot lie where they should are left out.</summary>
    public void SetStacks(IEnumerable<(int Slot, ItemStack Stack)> stacks)
    {
        Clear();
        foreach (var (slot, stack) in stacks) PutFree(slot, stack);
    }

    /// <summary>All stacks with their slots, for saving.</summary>
    public List<SavedStack> ToStacks(Func<ushort, string?> nameOf)
    {
        var result = new List<SavedStack>();
        for (int slot = 0; slot < _slots.Length; slot++)
            if (!_slots[slot].IsEmpty && nameOf(_slots[slot].Item) is { } name) result.Add(new SavedStack(slot, name, _slots[slot].Count));
        result.AddRange(_lost);
        return result;
    }

    /// <summary>
    /// Replaces the contents from saved stacks. Bad counts are skipped, unknown names kept for the next save; a stack that cannot
    /// lie in its slot any more, or was in the hand, goes where there is room.
    /// </summary>
    public void LoadStacks(IEnumerable<SavedStack?> stacks, Func<string, ushort?> idOf)
    {
        Clear();
        var homeless = new List<ItemStack>();
        foreach (var saved in stacks)
        {
            if (saved?.Item is not { } name || saved.Count is <= 0 or > MaxCount) continue;
            if (idOf(name) is not { } id)
            {
                if (name.Length > 0) _lost.Add(saved);
                continue;
            }
            var stack = new ItemStack(id, saved.Count);
            if (!PutFree(saved.Slot, stack)) homeless.Add(stack);
        }
        foreach (var stack in homeless) Add(stack.Item, stack.Count);
    }

    private bool IsBar(int slot) => _isPlayer && slot < HotbarSlots;

    // Puts a whole stack where nothing lies.
    private bool PutFree(int slot, ItemStack stack)
    {
        if (stack.IsEmpty || !Fits(stack.Item, slot) || stack.Count > _rules.ShapeOf(stack.Item).Stack || Under(stack.Item, slot).Count > 0) return false;
        Set(slot, stack);
        return true;
    }

    // The first place in the grid that is free, column by column.
    private int? FreeSpot(ushort item)
    {
        for (int x = 0; x < GridWidth; x++)
            for (int y = 0; y < GridHeight; y++)
            {
                int slot = GridStart + y * GridWidth + x;
                if (_cover[slot - GridStart] == Free && Fits(item, slot) && Under(item, slot).Count == 0) return slot;
            }
        return null;
    }

    private IEnumerable<int> Cells(ushort item, int slot)
    {
        var shape = _rules.ShapeOf(item);
        for (int y = 0; y < shape.Height; y++)
            for (int x = 0; x < shape.Width; x++)
                yield return slot - GridStart + y * GridWidth + x;
    }

    // The only place that writes a slot, so that the covered cells always match.
    private void Set(int slot, ItemStack stack)
    {
        if (stack.IsEmpty) stack = default;
        if (IsGrid(slot) && _slots[slot].Item != stack.Item)
        {
            if (!_slots[slot].IsEmpty) foreach (int cell in Cells(_slots[slot].Item, slot)) _cover[cell] = Free;
            if (!stack.IsEmpty) foreach (int cell in Cells(stack.Item, slot)) _cover[cell] = slot;
        }
        _slots[slot] = stack;
    }
}
