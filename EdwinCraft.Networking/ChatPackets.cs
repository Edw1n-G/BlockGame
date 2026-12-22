namespace EdwinCraft.Networking;

/// <summary>Client → server: the player says something to everyone. Who says it is the connection.</summary>
public sealed record ChatSayPacket(uint ConnectionGeneration, string Text) : Packet
{
    public override PacketId Id => PacketId.ChatSay;
}

/// <summary>Server → every client: a chat line. An empty <paramref name="Name"/> is the server itself.</summary>
public sealed record ChatLinePacket(uint ConnectionGeneration, string Name, string Text) : Packet
{
    public override PacketId Id => PacketId.ChatLine;
}

/// <summary>Server → client: everyone who is here now, sent whenever someone joins or leaves.</summary>
public sealed record PlayerListPacket(uint ConnectionGeneration, IReadOnlyList<(int PlayerId, string Name)> Players) : Packet
{
    public override PacketId Id => PacketId.PlayerList;
}
