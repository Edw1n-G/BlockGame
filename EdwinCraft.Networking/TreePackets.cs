namespace EdwinCraft.Networking;

/// <summary>What happened to a tree: a cut branch (or the whole tree) or a planted sapling.</summary>
public enum TreeEventKind : byte
{
    /// <summary>The branch with key <see cref="TreeEvent.Value"/> of the tree on column (X, Z) was cut; key 0 fells the tree.</summary>
    Cut = 0,
    /// <summary>A sapling was planted in cell (X, Y, Z); <see cref="TreeEvent.Value"/> is the roll that picks species and shape.</summary>
    Plant = 1,
}

/// <summary>One tree change. Trees are identified by their base column, which is unique (trees never stand closer).</summary>
public readonly record struct TreeEvent(TreeEventKind Kind, int X, int Y, int Z, uint Value);

/// <summary>Client → server: tree changes the sender made.</summary>
public sealed record TreeEditsPacket(uint ConnectionGeneration, IReadOnlyList<TreeEvent> Events) : Packet
{
    public override PacketId Id => PacketId.TreeEdits;
}

/// <summary>Server → client: accepted tree changes (live, or the backlog after joining), the sender's own included.</summary>
public sealed record TreeChangesPacket(uint ConnectionGeneration, IReadOnlyList<TreeEvent> Events) : Packet
{
    public override PacketId Id => PacketId.TreeChanges;
}
