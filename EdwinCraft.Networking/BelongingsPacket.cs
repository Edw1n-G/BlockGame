using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>One inventory slot on the wire.</summary>
public readonly record struct WireStack(ushort Slot, ushort Item, ushort Count);

/// <summary>What a player has that is not their place: the inventory with its selected slot, health and the bed they come back to.</summary>
public sealed record Belongings(IReadOnlyList<WireStack> Stacks, byte Slot, float Health, (int X, int Y, int Z)? Bed)
{
    /// <summary>Compares the contents; the generated equality would only compare the lists' references.</summary>
    public bool Same(Belongings? other) => other != null && Slot == other.Slot && Health == other.Health && Bed == other.Bed && Stacks.SequenceEqual(other.Stacks);

    /// <summary>Without stacks that cannot exist and with health in range: whatever a client sends is stored, so it must at least make sense.</summary>
    public Belongings Checked(int blockCount) => this with
    {
        Stacks = [.. Stacks.Where(s => s.Item != 0 && s.Item < blockCount && s.Count is > 0 and <= Inventory.MaxCount && s.Slot < Protocol.MaxStacks).DistinctBy(s => s.Item).DistinctBy(s => s.Slot)],
        Slot = Math.Min(Slot, (byte)(Inventory.HotbarSlots - 1)),
        Health = Math.Clamp(Health, 0, PlayerHealth.Max),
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
