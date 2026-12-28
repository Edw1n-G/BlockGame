using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Loads and unloads single chunks; all that choosing the chunks around the player needs to know of <see cref="ChunkProvider"/>.</summary>
public interface IChunkLoader
{
    ChunkPipelineMetrics Metrics { get; }

    /// <summary>Whether requests are still being worked out, so that more chunks may start loading by themselves.</summary>
    bool IsBusy => false;

    /// <summary>Requests a chunk unless it is already loaded or pending. May block and is called without locks held.</summary>
    void RequestChunk(ChunkCoord coord);

    /// <summary>Unloads a chunk or cancels its request; does nothing for an unknown one. Must not block.</summary>
    void UnloadChunk(ChunkCoord coord);

    /// <summary>Unloads every chunk that has data or a mesh, on all levels.</summary>
    void UnloadLoadedChunks();
}
