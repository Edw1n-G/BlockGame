namespace EdwinCraft.Core.Player;

/// <summary>Moves blocks between a chest and the player: a positive amount into the chest, a negative one out of it.</summary>
/// <param name="slot">The player's slot they come from or should go to; null for any.</param>
public delegate void ChestMove(ushort block, int amount, int? slot = null);

/// <summary>What the player holds with the mouse: an amount from a slot of the inventory or the open chest.</summary>
public readonly record struct HeldStack(bool InChest, int Slot, ushort Item, int Amount);

/// <summary>
/// Moving stacks in an open inventory or chest: something is taken into the hand and put down elsewhere. Until then it
/// stays in its slot, so closing the menu halfway loses nothing. What cannot go where it is put stays where it was.
/// </summary>
public sealed class SlotMover
{
    /// <summary>What is in the hand; null for nothing.</summary>
    public HeldStack? Held { get; private set; }

    /// <summary>Takes a stack or the bigger half of it into the hand; an empty slot leaves the hand empty.</summary>
    public void Take(Inventory from, int slot, bool half = false, bool inChest = false)
    {
        Held = null;
        if (slot < 0 || slot >= from.Slots.Count || from.Slots[slot] is not { IsEmpty: false } stack) return;
        Held = new HeldStack(inChest, slot, stack.Item, half ? (stack.Count + 1) / 2 : stack.Count);
    }

    /// <summary>Puts what is held, or one of it, into a slot of the player's inventory.</summary>
    /// <param name="move">The open chest's; null when none is open.</param>
    public void Put(Inventory carried, int slot, ChestMove? move = null, bool one = false)
    {
        if (Held is not { } held) return;
        int amount = one ? 1 : held.Amount;
        bool done = false;
        if (held.InChest)
        {
            done = move != null && carried.Fits(held.Item, slot) && (carried.Slots[slot].IsEmpty || carried.Slots[slot].Item == held.Item);
            if (done) move!(held.Item, -amount, slot);
        }
        // A server's answer can have changed the slot in the meantime.
        else if (held.Slot < carried.Slots.Count && carried.Slots[held.Slot].Item == held.Item) done = carried.Move(held.Slot, slot, amount);
        After(held, amount, done, one);
    }

    /// <summary>Puts what is held, or one of it, into the open chest.</summary>
    public void PutIntoChest(ChestMove move, bool one = false)
    {
        if (Held is not { } held) return;
        int amount = one ? 1 : held.Amount;
        if (!held.InChest) move(held.Item, amount, held.Slot);
        After(held, amount, !held.InChest, one);
    }

    // Putting down one by one goes on until the hand is empty, also after a slot that did not take any.
    private void After(HeldStack held, int amount, bool done, bool one)
    {
        int left = held.Amount - (done ? amount : 0);
        Held = one && left > 0 ? held with { Amount = left } : null;
    }

    /// <summary>A click on a slot of the inventory: takes its stack, or puts the held one there.</summary>
    public void Click(Inventory carried, int slot, ChestMove? move = null)
    {
        if (Held == null) Take(carried, slot);
        else Put(carried, slot, move);
    }

    /// <summary>A right click on a slot of the inventory: takes half of its stack, or puts one of the held stack there.</summary>
    public void RightClick(Inventory carried, int slot, ChestMove? move = null)
    {
        if (Held == null) Take(carried, slot, half: true);
        else Put(carried, slot, move, one: true);
    }

    public void Drop() => Held = null;
}
