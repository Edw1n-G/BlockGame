using System.Numerics;

namespace EdwinCraft.Networking;

/// <summary>
/// One numbered movement command on the wire: the same data as Core's <c>PlayerCommand</c> (movement axes, view yaw,
/// sprint) plus the pitch for the view, the movement mode the player wants and a sequence number. No positions and no
/// client-chosen durations: every command is one simulation tick.
/// </summary>
public readonly record struct WireCommand(uint Sequence, Vector3 Axes, float YawDegrees, float PitchDegrees, bool Sprint, bool Walk = false);

/// <summary>
/// Client → server on the sequenced player channel: the newest commands, repeating a short recent history so a lost
/// packet does not lose input. <paramref name="AckedSnapshotTick"/> is the newest server snapshot the client has;
/// <paramref name="Held"/> is the block in the player's hand (0 for none), only for the others to see.
/// </summary>
public sealed record InputBatchPacket(uint ConnectionGeneration, uint AckedSnapshotTick, IReadOnlyList<WireCommand> Commands, ushort Held = 0) : Packet
{
    public override PacketId Id => PacketId.InputBatch;
}

/// <summary>
/// One player's state in a snapshot: feet position, view, mode, and the body state a client needs to replay its own
/// commands (vertical speed, on ground). <paramref name="Epoch"/> changes when the server moves the player
/// discontinuously (teleport, respawn), so clients reset prediction and interpolation instead of sliding.
/// <paramref name="Held"/> is the block in the hand as the player's game says, unchecked: it only shows.
/// </summary>
public readonly record struct PlayerState(int PlayerId, Vector3 Position, float YawDegrees, float PitchDegrees, bool Walking,
    float VerticalVelocity = 0, bool OnGround = false, byte Epoch = 0, ushort Held = 0);

/// <summary>
/// Server → client on the sequenced player channel: players at <paramref name="ServerTick"/>, and the
/// newest of this client's commands the server has processed (null before the first one), for prediction and replay.
/// The receiver is always among them; of the others some may be missing, who left is in the <see cref="PlayerListPacket"/>.
/// </summary>
public sealed record PlayerSnapshotPacket(uint ConnectionGeneration, uint ServerTick, uint? AckedInputSequence, IReadOnlyList<PlayerState> Players) : Packet
{
    public override PacketId Id => PacketId.PlayerSnapshot;
}
