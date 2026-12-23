using System.Numerics;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Networking;

/// <summary>
/// Server → client on joining: this server moves the NPCs, so the client must not have its own. The names are the
/// character files the snapshots refer to by index; a client without one of them leaves that kind out.
/// </summary>
public sealed record NpcKindsPacket(uint ConnectionGeneration, IReadOnlyList<string> Names) : Packet
{
    public override PacketId Id => PacketId.NpcKinds;
}

/// <summary>
/// Server → client, reliable: which house some of the NPCs around the receiver live in
/// (<see cref="Residence.Seed"/>), told once for each, because they never move.
/// </summary>
public sealed record NpcHomesPacket(uint ConnectionGeneration, IReadOnlyList<(int Npc, ulong House)> Homes) : Packet
{
    public override PacketId Id => PacketId.NpcHomes;
}

/// <summary>One NPC in a snapshot (20 bytes). <paramref name="Kind"/> is an index into <see cref="NpcKindsPacket.Names"/>, <paramref name="Yaw"/> is in radians.</summary>
public readonly record struct WireNpc(int Id, byte Kind, Vector3 Feet, float Yaw, NpcAction Action, byte Health, bool KnockedOut, bool HasProduct = false);

/// <summary>Server → client on its own sequenced channel: the NPCs around the receiver at <paramref name="ServerTick"/>. One that is missing is gone.</summary>
public sealed record NpcSnapshotPacket(uint ConnectionGeneration, uint ServerTick, IReadOnlyList<WireNpc> Npcs) : Packet
{
    public override PacketId Id => PacketId.NpcSnapshot;
}

/// <summary>Client → server: the sender punched an NPC. The server checks reach and rate as for players.</summary>
public sealed record NpcHitPacket(uint ConnectionGeneration, int NpcId) : Packet
{
    public override PacketId Id => PacketId.NpcHit;
}

/// <summary>Client → server: the sender uses what they hold on an animal: food is given to it, a jug is filled, wool is shorn (<see cref="NpcProduct.Tool"/>). The server checks the hand (as told in the last input) and the reach.</summary>
public sealed record NpcFeedPacket(uint ConnectionGeneration, int NpcId) : Packet
{
    public override PacketId Id => PacketId.NpcFeed;
}

/// <summary>Server → every client: <paramref name="AttackerId"/> hit an NPC; everyone shows the punch and the red flash.</summary>
public sealed record NpcHurtPacket(uint ConnectionGeneration, int AttackerId, int NpcId) : Packet
{
    public override PacketId Id => PacketId.NpcHurt;
}
