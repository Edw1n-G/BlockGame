using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Networking;

namespace EdwinCraft.Systems;

/// <summary>
/// Block changes from the server for chunks that are not loaded yet. Kept by chunk: a world that was built in for long
/// has hundreds of thousands of them, most of them far away, and they are looked through several times a second.
/// </summary>
internal sealed class WaitingBlocks
{
    private readonly Dictionary<ChunkCoord, Dictionary<(int X, int Y, int Z), ushort>> _chunks = new();

    public int Count { get; private set; }

    /// <summary>Remembers a change; a newer one for the same cell replaces it.</summary>
    public void Add(in BlockChange change)
    {
        var chunk = ChunkData.WorldToChunkCoord(change.X, change.Y, change.Z);
        if (!_chunks.TryGetValue(chunk, out var cells)) _chunks[chunk] = cells = new();
        if (cells.TryAdd((change.X, change.Y, change.Z), change.Block)) Count++;
        else cells[(change.X, change.Y, change.Z)] = change.Block;
    }

    /// <summary>Hands out and forgets the changes of all chunks that are loaded now.</summary>
    public void Take(Func<ChunkCoord, bool> isLoaded, Action<int, int, int, ushort> apply)
    {
        if (Count == 0) return;
        List<ChunkCoord>? ready = null;
        foreach (var chunk in _chunks.Keys)
            if (isLoaded(chunk)) (ready ??= new()).Add(chunk);
        if (ready == null) return;
        foreach (var chunk in ready)
        {
            _chunks.Remove(chunk, out var cells);
            Count -= cells!.Count;
            foreach (var ((x, y, z), block) in cells) apply(x, y, z, block);
        }
    }
}
