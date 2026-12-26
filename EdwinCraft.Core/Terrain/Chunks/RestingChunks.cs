namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>
/// Has chunks pack their blocks (<see cref="ChunkData.Rest"/>) some time after they were meshed: until then the chunks around
/// them read the blocks as well. A few per call, so that no frame gets long. Main thread only.
/// </summary>
internal sealed class RestingChunks
{
    private const long UnusedMilliseconds = 10_000;
    private const int PerUpdate = 16;

    private readonly Queue<(ChunkData Chunk, long Due)> _awake = new();

    public int Waiting => _awake.Count;

    /// <summary>To call whenever a chunk has got a mesh.</summary>
    public void Add(ChunkData chunk) => _awake.Enqueue((chunk, Environment.TickCount64 + UnusedMilliseconds));

    public void Update()
    {
        long now = Environment.TickCount64;
        for (int i = 0; i < PerUpdate && _awake.TryPeek(out var next) && next.Due <= now; i++)
        {
            _awake.Dequeue();
            if (!next.Chunk.Rest(UnusedMilliseconds)) Add(next.Chunk);
        }
    }

    public void Clear() => _awake.Clear();
}
