using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>What terrain is loaded around: the player in the game, a plain object in tests.</summary>
public interface IChunkFocus
{
    /// <summary>
    /// Raised with the LOD0 chunk to load around when the focus enters another one, and again for the same chunk when
    /// the area around it has to be checked (e.g. after the render distance changed).
    /// </summary>
    event Action<ChunkCoord>? OnChunkChanged;
}
