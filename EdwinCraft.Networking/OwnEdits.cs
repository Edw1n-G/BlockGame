namespace EdwinCraft.Networking;

/// <summary>
/// The cells this client changed that the server has not answered for yet. The own world shows a change at once, and what
/// the server sends meanwhile is older: breaking a block and placing another within one round trip would otherwise show
/// the gap again for a moment. The server's word counts again from its answer to the last own change of the cell on,
/// and every change gets one (an echo or a correction).
/// </summary>
public sealed class OwnEdits
{
    private readonly Dictionary<(int X, int Y, int Z), uint> _open = new();
    private uint _made;

    /// <summary>Cells still waiting for an answer.</summary>
    public int Count => _open.Count;

    /// <summary>Notes a change; call it for every change, in the order they are sent.</summary>
    public void Made(int x, int y, int z) => _open[(x, y, z)] = ++_made;

    /// <summary>Whether the server's block for this cell is newer than the own one.</summary>
    /// <param name="handled"><see cref="BlockChangesPacket.Handled"/> of the packet it came in.</param>
    public bool Accepts(in BlockChange change, uint handled)
    {
        var cell = (change.X, change.Y, change.Z);
        if (!_open.TryGetValue(cell, out uint last)) return true;
        if (handled < last) return false;
        _open.Remove(cell);
        return true;
    }
}
