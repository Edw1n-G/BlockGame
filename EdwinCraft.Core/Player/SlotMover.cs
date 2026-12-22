namespace EdwinCraft.Core.Player;

/// <summary>
/// Moving stacks in an open inventory: one is taken into the hand and put into another slot. Until then it stays in its
/// slot, so closing the menu halfway loses nothing.
/// </summary>
public sealed class SlotMover
{
    /// <summary>The slot whose stack is in the hand; null for none.</summary>
    public int? Held { get; private set; }

    /// <summary>Takes a stack into the hand; an empty slot leaves the hand empty.</summary>
    public void Take(Inventory inventory, int slot) =>
        Held = slot >= 0 && slot < inventory.Slots.Count && !inventory.Slots[slot].IsEmpty ? slot : null;

    /// <summary>Puts the held stack into a slot, changing places with what is there; back where it was when it does not fit.</summary>
    public void Put(Inventory inventory, int slot)
    {
        if (Held is { } from && from != slot) inventory.Swap(from, slot);
        Held = null;
    }

    /// <summary>A click on a slot: takes its stack, or puts the held one there.</summary>
    public void Click(Inventory inventory, int slot)
    {
        if (Held == null) Take(inventory, slot);
        else Put(inventory, slot);
    }

    public void Drop() => Held = null;
}
