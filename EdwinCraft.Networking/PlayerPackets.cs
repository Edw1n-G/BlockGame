using System.Numerics;

namespace EdwinCraft.Networking;

/// <summary>
/// One numbered movement command on the wire: the same data as Core's <c>PlayerCommand</c> (movement axes, view yaw,
/// sprint) plus the pitch for the view and a sequence number. No positions and no client-chosen durations.
/// </summary>
public readonly record struct WireCommand(uint Sequence, Vector3 Axes, float YawDegrees, float PitchDegrees, bool Sprint);

/// <summary>
/// Client → server on the sequenced player channel: the newest commands, repeating a short recent history so a lost
/// packet does not lose input. <paramref name="AckedSnapshotTick"/> is the newest server snapshot the client has.
/// </summary>
public sealed record InputBatchPacket(uint ConnectionGeneration, uint AckedSnapshotTick, IReadOnlyList<WireCommand> Commands) : Packet
{
    public override PacketId Id => PacketId.InputBatch;
}

/// <summary>One player's state in a snapshot.</summary>
public readonly record struct PlayerState(int PlayerId, Vector3 Position, float YawDegrees, float PitchDegrees, bool Walking);

/// <summary>
/// Server → client on the sequenced player channel: every relevant player at <paramref name="ServerTick"/>, and the
/// newest of this client's commands the server has processed (for prediction and replay).
/// </summary>
public sealed record PlayerSnapshotPacket(uint ConnectionGeneration, uint ServerTick, uint AckedInputSequence, IReadOnlyList<PlayerState> Players) : Packet
{
    public override PacketId Id => PacketId.PlayerSnapshot;
}
