using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>What terrain is loaded around: the player in the game, a plain object in tests.</summary>
public interface IChunkFocus
{
    /// <summary>
    /// Raised with the LOD0 chunk to load around when the focus enters another one, and for the first one
    /// once everything is ready.
    /// </summary>
    event Action<ChunkCoord>? OnChunkChanged;
}
