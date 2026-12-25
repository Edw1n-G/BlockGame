using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Jobs;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Turns requests for chunks into load jobs, at most one per chunk that is not there yet.</summary>
internal sealed class ChunkRequests(ChunkLifetimeStore lifetime, ResidentChunkMeshes resident, JobScheduler? scheduler, ChunkPipelineMetrics metrics)
{
    /// <summary>Does nothing without a scheduler, or when the chunk is loaded or on its way.</summary>
    public void Request(ChunkCoord coord, JobPriority priority)
    {
        if (scheduler is null || Begin(coord) is not { } generation) return;
        metrics.Requested();
        if (!scheduler.Enqueue(new ChunkLoadOrGenerateJob(coord, generation), priority)) lifetime.Complete(coord, generation);
    }

    /// <summary>Reserves the chunk for one request and returns its token; null when it is loaded or on its way.</summary>
    public long? Begin(ChunkCoord coord) => lifetime.Begin(coord, () => resident.ByCoordinate.ContainsKey(coord));
}
