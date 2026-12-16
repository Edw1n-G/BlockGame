using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>Where far terrain should show real (edited) blocks instead of the generator's terrain.</summary>
public interface IEditedTerrain
{
    /// <summary>Real blocks of an edited LOD0 chunk, or null where the generated terrain is still right.</summary>
    ChunkData? Edited(ChunkCoord coord);

    /// <summary>Whether any LOD0 chunk inside the far node <paramref name="node"/> was edited (cheap, no disk access).</summary>
    bool AnyWithin(ChunkCoord node);
}
