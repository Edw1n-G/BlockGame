namespace EdwinCraft.Core.Player;

/// <summary>An open chest or furnace, as far as moving things in and out goes.</summary>
public interface IChestMoves
{
    /// <summary>What is inside.</summary>
    Inventory Contents { get; }

    /// <summary>Puts items from one of the player's slots into a slot of the chest, or anywhere when that is null. What has to come out for it goes to the player.</summary>
    void Put(int from, int amount, int? slot);

    /// <summary>Takes items out of a slot of the chest, into the hand or straight into the inventory.</summary>
    void Take(int slot, int amount, bool intoHand);
}

/// <summary>Where the mouse is in an open inventory.</summary>
/// <param name="InChest">In the open chest instead of the player's inventory.</param>
/// <param name="Over">The slot of the item under the mouse; -1 for none.</param>
/// <param name="Target">The slot in which the held item would come to lie; null for anywhere (a furnace sorts by itself).</param>
public readonly record struct ItemSpot(bool InChest, int Over, int? Target);

/// <summary>
/// What clicks do with the items of an open inventory: with an empty hand they take, with a full one they put down or
/// exchange. It keeps nothing itself: what the mouse holds lies in <see cref="Inventory.Hand"/>.
/// </summary>
public sealed class ItemClicks(Inventory carried, IChestMoves? chest)
{
    /// <param name="across">Sends the stack straight to the other side.</param>
    /// <param name="split">Takes half of a stack.</param>
    public void Click(ItemSpot spot, bool across = false, bool split = false)
    {
        if (!carried.Hand.IsEmpty) Put(spot, Inventory.MaxCount);
        else if (across) SendAcross(spot);
        else Take(spot, split);
    }

    /// <summary>Takes half of a stack, or puts down one of the held one.</summary>
    public void RightClick(ItemSpot spot)
    {
        if (carried.Hand.IsEmpty) Take(spot, half: true);
        else Put(spot, 1);
    }

    /// <summary>Takes everything there is room for out of the chest.</summary>
    public void TakeEverything()
    {
        if (chest == null) return;
        // A server's answers come later, so the room is counted on a copy.
        var after = carried.Clone();
        for (int slot = 0; slot < chest.Contents.Slots.Count; slot++)
            if (chest.Contents.Slots[slot] is { IsEmpty: false } stack && after.Fill(stack.Item, stack.Count) is > 0 and var room)
                chest.Take(slot, room, intoHand: false);
    }

    private void Take(ItemSpot spot, bool half)
    {
        var stack = At(spot);
        if (stack.IsEmpty) return;
        int amount = half ? (stack.Count + 1) / 2 : stack.Count;
        if (spot.InChest) chest?.Take(spot.Over, amount, intoHand: true);
        else carried.PickUp(spot.Over, amount);
    }

    private void Put(ItemSpot spot, int amount)
    {
        var held = carried.Hand;
        amount = Math.Min(amount, held.Count);
        if (!spot.InChest)
        {
            if (spot.Target is { } slot) carried.PutDown(slot, amount);
        }
        else if (chest != null && (spot.Target is not { } into || Inventory.CanPutPart(chest.Contents, held, into, amount)))
            chest.Put(Inventory.HandSlot, amount, spot.Target);
    }

    private void SendAcross(ItemSpot spot)
    {
        var stack = At(spot);
        if (stack.IsEmpty) return;
        if (chest == null) carried.SendAcross(spot.Over);
        else if (!spot.InChest) chest.Put(spot.Over, stack.Count, null);
        else if (carried.RoomFor(stack.Item, stack.Count) is > 0 and var room) chest.Take(spot.Over, room, intoHand: false);
    }

    private ItemStack At(ItemSpot spot) => (spot.InChest ? chest?.Contents : carried) is { } side && spot.Over >= 0 && spot.Over < side.Slots.Count ? side.Slots[spot.Over] : default;
}
