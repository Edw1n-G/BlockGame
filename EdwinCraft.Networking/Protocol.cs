namespace EdwinCraft.Networking;

/// <summary>
/// Stable wire values: protocol version, packet ids, channels and size limits. Changing a value or a packet layout
/// needs a new <see cref="Version"/>.
/// </summary>
public static class Protocol
{
    /// <summary>Raised whenever a packet layout or meaning changes.</summary>
    public const ushort Version = 25;

    /// <summary>Transport connection key: filters out stray traffic before the handshake. Not a password.</summary>
    public const string ConnectionKey = "EdwinCraft";

    /// <summary>Hard ceiling for one application message (options may lower it).</summary>
    public const int MaxMessageBytes = 256 * 1024;

    /// <summary>Longest player name in characters.</summary>
    public const int MaxNameLength = 32;
    /// <summary>Longest encoded world graph in characters.</summary>
    public const int MaxWorldGraphLength = 16 * 1024;
    /// <summary>Longest free-text detail (reject and goodbye reasons).</summary>
    public const int MaxDetailLength = 256;
    /// <summary>Longest list of mods in a hello, in characters.</summary>
    public const int MaxModsLength = 16 * 1024;
    /// <summary>Longest chat line in characters.</summary>
    public const int MaxChatLength = 200;
    /// <summary>Most movement commands in one input batch (the recent history is repeated against loss).</summary>
    public const int MaxCommandsPerBatch = 32;
    /// <summary>Most players in one snapshot.</summary>
    public const int MaxPlayersPerSnapshot = 30;
    /// <summary>Most block changes in one block packet (13 bytes each).</summary>
    public const int MaxBlockChangesPerPacket = 1024;
    /// <summary>Most tree events in one packet.</summary>
    public const int MaxTreeEventsPerPacket = 512;

    /// <summary>Most kinds of blocks in one list of a chest packet.</summary>
    public const int MaxChestItems = 4096;

    /// <summary>Most inventory slots a player can have on the wire.</summary>
    public const int MaxStacks = 1024;

    /// <summary>Most NPCs in one snapshot: a sequenced message is never split, so it has to fit one datagram.</summary>
    public const int MaxNpcsPerSnapshot = 44;
    /// <summary>Most NPC kinds a server may name, and the longest name.</summary>
    public const int MaxNpcKinds = 255, MaxKindNameLength = 64;
    /// <summary>Most residents in one <see cref="PacketId.NpcHomes"/> packet.</summary>
    public const int MaxNpcHomes = 64;

    /// <summary>Bytes in one part of a planet, and the largest planet a client takes.</summary>
    public const int PlanetPartBytes = 960, MaxPlanetBytes = 16 * 1024 * 1024;

    /// <summary>Channel 0, reliable ordered: handshake, player lifecycle, view and subscription control.</summary>
    public const byte ControlChannel = 0;
    /// <summary>Channel 1, sequenced: one stream per direction (client input batches, server player snapshots).</summary>
    public const byte PlayerChannel = 1;
    /// <summary>Channel 2, reliable ordered: block requests, results and chunk deltas.</summary>
    public const byte WorldChannel = 2;
    /// <summary>Channel 3, reliable but in any order: requests for the parts of a planet, before the player joins.</summary>
    public const byte ChunkChannel = 3;
    /// <summary>Channel 4, sequenced: server NPC snapshots, apart from the players' so that neither replaces the other.</summary>
    public const byte NpcChannel = 4;
    /// <summary>
    /// Channels from 5 on, reliable but in any order: the parts of a planet take turns on them (<see cref="PlanetChannel"/>). The
    /// transport has only so much under way per channel (64 packets), so one alone is slow on a long or bad line.
    /// </summary>
    public const byte FirstPlanetChannel = 5;
    public const int PlanetChannels = 16;
    /// <summary>Number of channels the transport opens.</summary>
    public const int ChannelCount = FirstPlanetChannel + PlanetChannels;

    /// <summary>The channel for a part of the planet.</summary>
    public static byte PlanetChannel(int part) => (byte)(FirstPlanetChannel + part % PlanetChannels);

    /// <summary>The channel and delivery each packet uses.</summary>
    public static (byte Channel, Delivery Delivery) Route(PacketId id) => id switch
    {
        PacketId.InputBatch or PacketId.PlayerSnapshot => (PlayerChannel, Delivery.Sequenced),
        PacketId.NpcSnapshot => (NpcChannel, Delivery.Sequenced),
        PacketId.PlanetRequest => (ChunkChannel, Delivery.ReliableUnordered),
        PacketId.PlanetPart => (FirstPlanetChannel, Delivery.ReliableUnordered),
        PacketId.BlockEdits or PacketId.BlockChanges or PacketId.TreeEdits or PacketId.TreeChanges
            or PacketId.ChestMove or PacketId.ChestContents or PacketId.TreeHistoryEdits or PacketId.TreeHistory => (WorldChannel, Delivery.ReliableOrdered),
        _ => (ControlChannel, Delivery.ReliableOrdered),
    };
}

/// <summary>First byte of every message.</summary>
public enum PacketId : byte
{
    Hello = 1,
    Welcome = 2,
    Reject = 3,
    Ready = 4,
    Goodbye = 5,
    Challenge = 6,
    Proof = 7,
    PlanetRequest = 8,
    PlanetPart = 9,
    InputBatch = 16,
    PlayerSnapshot = 17,
    BlockEdits = 32,
    BlockChanges = 33,
    TreeEdits = 34,
    TreeChanges = 35,
    ChestMove = 36,
    ChestContents = 37,
    TreeHistoryEdits = 38,
    TreeHistory = 39,
    Hit = 48,
    PlayerHit = 49,
    NpcHit = 50,
    NpcHurt = 51,
    NpcKinds = 52,
    NpcSnapshot = 53,
    NpcFeed = 54,
    NpcHomes = 55,
    WorldClock = 64,
    Sleep = 65,
    Respawn = 66,
    ChatSay = 80,
    ChatLine = 81,
    PlayerList = 82,
    Belongings = 96,
}
