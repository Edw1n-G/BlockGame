namespace EdwinCraft.Networking;

/// <summary>A decoded message. Packets are plain data: they never run gameplay or look anything up.</summary>
public abstract record Packet
{
    public abstract PacketId Id { get; }
}

/// <summary>Client → server, first message: who connects and with which protocol and content.</summary>
/// <param name="ContentFingerprint">The client's block manifest fingerprint (see <c>BlockManifest</c>); must match exactly.</param>
/// <param name="Mods">The mods both sides must share, one per line (<c>ModSet.SharedMods</c>).</param>
public sealed record HelloPacket(ushort ProtocolVersion, string PlayerName, ulong ContentFingerprint, string Mods = "") : Packet
{
    public override PacketId Id => PacketId.Hello;
}

/// <summary>Server → client, answer to a hello that fits: random bytes to sign, never used twice.</summary>
public sealed record ChallengePacket(byte[] Challenge) : Packet
{
    public override PacketId Id => PacketId.Challenge;
}

/// <summary>Client → server: the player's public key and the challenge signed with it (see <see cref="ClientIdentity"/>).</summary>
public sealed record ProofPacket(byte[] PublicKey, byte[] Signature) : Packet
{
    public override PacketId Id => PacketId.Proof;
}

/// <summary>What a world is and the rules a session runs with, as the server sends them in <see cref="WelcomePacket"/>.</summary>
/// <param name="Planet">The planet the ground follows, which a client fetches before it is ready; null for a world without one.</param>
public sealed record WorldDescription(int Seed, string WorldGraph, int MapSize, bool WrapWorld, bool Trees, bool Caves, bool Biomes,
    bool Water, int TickRate, float PlayerMoveSpeed, PlanetOffer? Planet = null);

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
    /// <summary>The name belongs to another player on this server.</summary>
    NameTaken = 7,
    /// <summary>The signature does not fit the key.</summary>
    BadProof = 8,
    /// <summary>The server only lets in players it knows.</summary>
    NotInvited = 9,
    /// <summary>The mods differ; the detail is a <see cref="ModDifference"/>.</summary>
    ModMismatch = 10,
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

/// <summary>Why a connection is ended on purpose; the game decides by it whether to join again by itself.</summary>
public enum GoodbyeReason : byte
{
    /// <summary>The player left.</summary>
    Leaving = 0,
    /// <summary>The server ends or restarts.</summary>
    Stopping = 1,
    /// <summary>Whoever runs the server ended this player's connection.</summary>
    SentAway = 2,
    /// <summary>The same player joined again on another connection.</summary>
    JoinedElsewhere = 3,
    /// <summary>More waited for the player than the server keeps.</summary>
    TooSlow = 4,
}

/// <summary>Either side, before a clean disconnect.</summary>
public sealed record GoodbyePacket(uint ConnectionGeneration, GoodbyeReason Reason, string Detail) : Packet
{
    public override PacketId Id => PacketId.Goodbye;
}
