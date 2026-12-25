using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Builds loaded far chunks again after an edit below them, so it shows once the player has walked away.</summary>
internal sealed class FarChunkRefresher(ChunkLifetimeStore lifetime, ChunkMeshPublisher meshes, JobScheduler? scheduler)
{
    /// <summary>
    /// Starts a rebuild of the loaded far chunks whose samples cover an edited LOD0 chunk: its ancestor on each level
    /// that mips edits in, and the neighbors whose border samples reach into it. Call under the lifetime gate.
    /// </summary>
    public void RefreshAbove(ChunkCoord coord)
    {
        if (coord.LodLevel != 0 || scheduler is null) return;
        Span<ChunkCoord> nodes = stackalloc ChunkCoord[27];
        for (int level = 1; level <= LodMipper.MaxEditLevel; level++)
        {
            int count = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                var node = new ChunkCoord(WorldWrap.Chunk((coord.X + dx) >> level, level), (coord.Y + dy) >> level,
                    WorldWrap.Chunk((coord.Z + dz) >> level, level), (byte)level);
                if (nodes[..count].Contains(node)) continue;
                nodes[count++] = node;
                if (lifetime.Data.TryGetValue(node, out var current))
                    scheduler.Enqueue(new FarChunkRefreshJob(node, current), JobPriority.Background);
            }
        }
    }

    /// <summary>Puts rebuilt data in place of <paramref name="old"/> if that is still loaded, then remeshes it.</summary>
    public bool Replace(ChunkCoord coord, ChunkData old, ChunkData replacement)
    {
        lock (lifetime.Gate)
            if (!lifetime.Data.TryUpdate(coord, replacement, old)) return false;
        meshes.Remesh(coord);
        return true;
    }
}
