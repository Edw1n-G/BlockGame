namespace EdwinCraft.Networking;

/// <summary>What happened to a tree: a cut branch (or the whole tree), a planted sapling, or fruit picked and grown back.</summary>
public enum TreeEventKind : byte
{
    /// <summary>The branch with key <see cref="TreeEvent.Value"/> of the tree standing in cell (X, Y, Z) was cut; key 0 fells the tree.</summary>
    Cut = 0,
    /// <summary>A sapling was planted in cell (X, Y, Z); <see cref="TreeEvent.Value"/> is the roll that picks species and shape.</summary>
    Plant = 1,
    /// <summary>The fruit named <see cref="TreeEvent.Value"/> of the tree standing in cell (X, Y, Z) was picked.</summary>
    Pick = 2,
    /// <summary>That fruit hangs there again. Only the server says so, so everyone sees the same fruit.</summary>
    Regrow = 3,
    /// <summary>The tree planted in cell (X, Y, Z) was planted <see cref="TreeEvent.Value"/> seconds ago. Only the server says so, to joining players.</summary>
    Age = 4,
}

/// <summary>One tree change. Trees are identified by the cell their trunk base stands in.</summary>
public readonly record struct TreeEvent(TreeEventKind Kind, int X, int Y, int Z, uint Value);

/// <summary>What tree changes mean for the trunks that stop bodies; the server and its clients both go through here.</summary>
public static class TrunkEvents
{
    public static void Apply(this Core.Vegetation.SharedTrunks trunks, TreeEvent change)
    {
        if (change is { Kind: TreeEventKind.Cut, Value: 0 }) trunks.Fell(change.X, change.Y, change.Z);
        else if (change.Kind == TreeEventKind.Plant) trunks.Plant(change.X, change.Y, change.Z, change.Value);
        else if (change.Kind == TreeEventKind.Age) trunks.SetAge(change.X, change.Y, change.Z, change.Value);
    }
}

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
