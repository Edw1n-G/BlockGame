using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>One slot of an inventory or a chest on the wire.</summary>
public readonly record struct WireStack(ushort Slot, ushort Item, ushort Count)
{
    /// <summary>What lies in the slots of an inventory.</summary>
    public static IReadOnlyList<WireStack> Of(Inventory inventory)
    {
        var stacks = new List<WireStack>();
        for (int slot = 0; slot < inventory.Slots.Count; slot++)
            if (inventory.Slots[slot] is { IsEmpty: false } stack) stacks.Add(new((ushort)slot, stack.Item, (ushort)stack.Count));
        return stacks;
    }
}

/// <summary>How often the tool in use of one kind was used (<see cref="ToolWear"/>).</summary>
public readonly record struct WireWear(ushort Item, ushort Uses);

/// <summary>What a player has that is not their place: the inventory with its selected slot, health, food, the bed they come back to and how worn their tools are.</summary>
public sealed record Belongings(IReadOnlyList<WireStack> Stacks, byte Slot, float Health, (int X, int Y, int Z)? Bed, IReadOnlyList<WireWear>? Wear = null,
    float Food = PlayerHealth.Max)
{
    /// <summary>The worn tools; empty when all are like new.</summary>
    public IReadOnlyList<WireWear> Wear { get; init; } = Wear ?? [];

    /// <summary>Compares the contents; the generated equality would only compare the lists' references.</summary>
    public bool Same(Belongings? other) => other != null && Slot == other.Slot && Health == other.Health && Food == other.Food && Bed == other.Bed && Stacks.SequenceEqual(other.Stacks) && Wear.SequenceEqual(other.Wear);

    /// <summary>Without stacks that cannot exist and with health and food in range: whatever a client sends is stored, so it must at least make sense.</summary>
    public Belongings Checked(int blockCount) => this with
    {
        Stacks = [.. Stacks.Where(s => s.Item != 0 && s.Item < blockCount && s.Count is > 0 and <= Inventory.MaxCount && s.Slot < Protocol.MaxStacks).DistinctBy(s => s.Slot)],
        Wear = [.. Wear.Where(w => w.Item != 0 && w.Item < blockCount && w.Uses > 0).DistinctBy(w => w.Item)],
        Slot = Math.Min(Slot, (byte)(Inventory.HotbarSlots - 1)),
        Health = Math.Clamp(Health, 0, PlayerHealth.Max),
        Food = Math.Clamp(Food, 0, PlayerHealth.Max),
    };
}

/// <summary>
/// Server → client on joining: what the server kept for this player, or null when it has nothing and the player goes on
/// with what their own game remembers. Client → server after that: what the player has now, whenever it changed.
/// </summary>
public sealed record BelongingsPacket(uint ConnectionGeneration, Belongings? Belongings) : Packet
{
    public override PacketId Id => PacketId.Belongings;
}
