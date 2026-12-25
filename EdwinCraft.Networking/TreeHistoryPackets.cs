using EdwinCraft.Core.Vegetation.Growth;

namespace EdwinCraft.Networking;

/// <summary>Client → server: what the sender did to trees. The server sets the time, whatever is in there.</summary>
public sealed record TreeHistoryEditsPacket(uint ConnectionGeneration, IReadOnlyList<TreeChange> Changes) : Packet
{
    public override PacketId Id => PacketId.TreeHistoryEdits;
}

/// <summary>Server → client: changes the server kept, with their time (live, or the whole history after joining), the sender's own included.</summary>
public sealed record TreeHistoryPacket(uint ConnectionGeneration, IReadOnlyList<TreeChange> Changes) : Packet
{
    public override PacketId Id => PacketId.TreeHistory;
}
