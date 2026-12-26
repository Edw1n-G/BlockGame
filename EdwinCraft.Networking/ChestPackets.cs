namespace EdwinCraft.Networking;

/// <summary>
/// Client → server: the player looks into the chest at a block and moves <see cref="Amount"/> of <see cref="Block"/>: into
/// the chest when positive (the sender has already given them up), out of it when negative, 0 only looks. <see cref="Slot"/> is
/// where in the chest, or <see cref="AnySlot"/>.
/// </summary>
public sealed record ChestMovePacket(uint ConnectionGeneration, int X, int Y, int Z, ushort Block, short Amount, ushort Slot = ChestMovePacket.AnySlot) : Packet
{
    public const ushort AnySlot = ushort.MaxValue;

    public override PacketId Id => PacketId.ChestMove;
}

/// <summary>
/// Server → client: what is in a chest now, to its viewers, and what the receiver gets into the inventory: blocks taken
/// out, blocks that had no room or had to make room, or everything from a chest they broke.
/// </summary>
public sealed record ChestContentsPacket(uint ConnectionGeneration, int X, int Y, int Z,
    IReadOnlyList<WireStack> Contents, IReadOnlyList<(ushort Block, int Count)> Given) : Packet
{
    public override PacketId Id => PacketId.ChestContents;
}
