using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Tells what LOD0 chunks are made of and when that changes.</summary>
public interface IChunkBlocks
{
    /// <summary>Raised when a chunk was generated or loaded, on the thread that did it.</summary>
    event Action<ChunkData>? ChunkArrived;

    /// <summary>Raised after a block was set, with its chunk, its place in it (<see cref="ChunkData.ToIndex"/>) and its new ID.</summary>
    event Action<ChunkCoord, int, ushort>? BlockChanged;
}
