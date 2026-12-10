namespace EdwinCraft.Networking;

/// <summary>A decoded message. Packets are plain data: they never run gameplay or look anything up.</summary>
public abstract record Packet
{
    public abstract PacketId Id { get; }
}

/// <summary>Client → server, first message: who connects and with which protocol and content.</summary>
/// <param name="ContentFingerprint">The client's block manifest fingerprint (see <c>BlockManifest</c>); must match exactly.</param>
public sealed record HelloPacket(ushort ProtocolVersion, string PlayerName, ulong ContentFingerprint) : Packet
{
    public override PacketId Id => PacketId.Hello;
}

/// <summary>What a world is and the rules a session runs with, as the server sends them in <see cref="WelcomePacket"/>.</summary>
public sealed record WorldDescription(int Seed, string WorldGraph, int MapSize, bool WrapWorld, bool Trees, bool Caves, bool Biomes,
    bool Water, int TickRate, float PlayerMoveSpeed);

/// <summary>
/// Server → client: the handshake was accepted. <paramref name="ConnectionGeneration"/> tags every later message of this
/// connection; <paramref name="WorldSessionId"/> tells different server world lifetimes apart.
/// </summary>
public sealed record WelcomePacket(uint ConnectionGeneration, ulong WorldSessionId, int PlayerId, WorldDescription World) : Packet
{
    public override PacketId Id => PacketId.Welcome;
}

/// <summary>Why a server turned a client away.</summary>
public enum RejectReason : byte
{
    ProtocolMismatch = 1,
    ContentMismatch = 2,
    ServerFull = 3,
    InvalidName = 4,
    ProtocolViolation = 5,
    HandshakeTimeout = 6,
}

/// <summary>Server → client: the handshake failed; the server disconnects right after.</summary>
public sealed record RejectPacket(RejectReason Reason, string Detail) : Packet
{
    public override PacketId Id => PacketId.Reject;
}

/// <summary>Client → server: the welcome was applied; the player may join.</summary>
public sealed record ReadyPacket(uint ConnectionGeneration) : Packet
{
    public override PacketId Id => PacketId.Ready;
}

/// <summary>Either side, before a clean disconnect.</summary>
public sealed record GoodbyePacket(uint ConnectionGeneration, string Detail) : Packet
{
    public override PacketId Id => PacketId.Goodbye;
}
