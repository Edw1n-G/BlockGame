namespace EdwinCraft.Networking;

/// <summary>One block cell and the block it holds (world block coordinates).</summary>
public readonly record struct BlockChange(int X, int Y, int Z, ushort Block);

/// <summary>
/// Client → server on the world channel: blocks the player changed with one action (a break or a place, including
/// blocks that fell because of it). The server checks and applies them, or answers with the real blocks.
/// </summary>
public sealed record BlockEditsPacket(uint ConnectionGeneration, IReadOnlyList<BlockChange> Changes) : Packet
{
    public override PacketId Id => PacketId.BlockEdits;
}

/// <summary>
/// Server → client on the world channel: blocks as the server has them. Accepted edits of every player, corrections
/// of this client's rejected edits, and after joining every edit made so far.
/// </summary>
/// <param name="Handled">How many of this client's own changes the server had looked at by then, see <see cref="OwnEdits"/>.</param>
public sealed record BlockChangesPacket(uint ConnectionGeneration, uint Handled, IReadOnlyList<BlockChange> Changes) : Packet
{
    public override PacketId Id => PacketId.BlockChanges;
}
