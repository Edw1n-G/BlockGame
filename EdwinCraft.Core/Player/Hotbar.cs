namespace EdwinCraft.Core.Player;

/// <summary>
/// The nine number-key slots. They start with the first nine blocks by ID (without blocks tagged
/// <see cref="NotOnStartingBarTag"/>); choosing a block that is not on the bar
/// (mouse wheel, middle-click pick) puts it into the selected slot, so every block can reach a number key however
/// many blocks the content has. Slots are saved by block name.
/// </summary>
public sealed class Hotbar
{
    public const int SlotCount = 9;

    private readonly ushort[] _slots;

    /// <summary>The block in each slot (0 = empty when the content has fewer than nine blocks).</summary>
    public IReadOnlyList<ushort> Slots => _slots;

    /// <summary>The selected slot, 0-based.</summary>
    public int Selected { get; private set; }

    /// <summary>A bar filled with block IDs 1..9, as far as <paramref name="placeableBlocks"/> reaches.</summary>
    public Hotbar(int placeableBlocks)
        : this(Enumerable.Range(1, Math.Max(0, placeableBlocks)).Select(id => (ushort)id)) { }

    /// <summary>A bar filled with the first nine of <paramref name="startBlocks"/>.</summary>
    public Hotbar(IEnumerable<ushort> startBlocks)
    {
        _slots = new ushort[SlotCount];
        int i = 0;
        foreach (ushort id in startBlocks)
        {
            if (i == SlotCount) break;
            if (id != 0) _slots[i++] = id;
        }
    }

    /// <summary>
    /// Tag of blocks that a new bar leaves out (ores, crafted blocks): they reach the bar once chosen or picked.
    /// </summary>
    public const string NotOnStartingBarTag = "tag:not_on_starting_hotbar";

    /// <summary>Selects a slot; empty or out-of-range slots are ignored. Returns the slot's block, or null.</summary>
    public ushort? SelectSlot(int slot)
    {
        if (slot < 0 || slot >= SlotCount || _slots[slot] == 0) return null;
        Selected = slot;
        return _slots[slot];
    }

    /// <summary>
    /// Makes <paramref name="blockId"/> the selected block: selects its slot when it is on the bar, otherwise
    /// puts it into the selected slot. Air is ignored.
    /// </summary>
    public void Choose(ushort blockId)
    {
        if (blockId == 0) return;
        int index = Array.IndexOf(_slots, blockId);
        if (index >= 0) Selected = index;
        else _slots[Selected] = blockId;
    }

    /// <summary>Slot contents by block name for saving (null for empty slots).</summary>
    public string?[] ToNames(Func<ushort, string?> nameOf) => _slots.Select(id => id == 0 ? null : nameOf(id)).ToArray();

    /// <summary>Restores saved slots; unknown names, air and duplicates leave that slot as it was.</summary>
    public void LoadNames(IReadOnlyList<string?>? names, Func<string, ushort?> idOf)
    {
        if (names == null) return;
        for (int i = 0; i < SlotCount && i < names.Count; i++)
        {
            if (names[i] is not { } name || idOf(name) is not { } id || id == 0) continue;
            int existing = Array.IndexOf(_slots, id);
            if (existing >= 0 && existing != i) _slots[existing] = _slots[i];
            _slots[i] = id;
        }
    }
}
