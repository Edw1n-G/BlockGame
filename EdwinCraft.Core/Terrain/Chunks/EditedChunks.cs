using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Knows the chunks that players changed: writes them to the disk store and shows them to far terrain.</summary>
internal sealed class EditedChunks(ChunkLifetimeStore lifetime) : IEditedTerrain
{
    /// <summary>Where edited chunks are saved; without one, edits are lost on unload.</summary>
    public ChunkStore? Store { get; set; }

    /// <inheritdoc />
    /// <remarks>An edited chunk is one loaded with edits, or saved.</remarks>
    public ChunkData? Edited(ChunkCoord coord)
    {
        bool saved = Store?.HasSaved(coord) == true;
        if (lifetime.Data.TryGetValue(coord, out var loaded) && (loaded.HasEdits || saved)) return loaded;
        return saved ? Store?.TryLoad(coord) : null;
    }

    /// <inheritdoc />
    public bool AnyWithin(ChunkCoord node) => Store?.HasSavedWithin(node) == true;

    /// <summary>Queues a chunk that is about to go for writing, if it has edits since its last save.</summary>
    public void SaveBeforeUnload(ChunkData data)
    {
        if (data.HasUnsavedEdits) Store?.Save(data);
    }

    /// <summary>Queues every loaded chunk with edits since its last save for writing and returns their number.</summary>
    public int SaveLoaded()
    {
        if (Store is not { } store) return 0;
        int saved = 0;
        lock (lifetime.Gate)
            foreach (var data in lifetime.Data.Values)
            {
                if (!data.HasUnsavedEdits) continue;
                int version = data.EditVersion;
                store.Save(data);
                data.MarkSaved(version);
                saved++;
            }
        return saved;
    }

    /// <summary>Saves pending edits, then neither loads nor saves chunks any more.</summary>
    public void DetachStore()
    {
        SaveLoaded();
        Store = null;
    }
}
