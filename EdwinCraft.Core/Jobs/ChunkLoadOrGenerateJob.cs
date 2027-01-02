using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Core.Jobs;

/// <summary>Loads saved chunk data or generates it, and publishes it only while its request token remains current.</summary>
public class ChunkLoadOrGenerateJob : IJob
{
    private ChunkCoord ChunkCoord;
    private readonly long _generation;
    
    public ChunkLoadOrGenerateJob(ChunkCoord chunkCoord, long generation)
    {
        this.ChunkCoord = chunkCoord;
        _generation = generation;
    }
    
    public void Execute(JobContext context)
    {
        bool published = false;
        try
        {
            // Unloaded while it waited, as happens to far chunks in fast flight.
            if (!context.Provider.IsRequestCurrent(ChunkCoord, _generation)) return;
            ChunkData? newChunk = context.Provider.Store?.TryLoad(ChunkCoord);
            if (newChunk is null)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                // Far chunks are asked for by their parent, whose samples often show that there is only air or rock.
                bool? solid = ChunkCoord.LodLevel > 0 && context.Provider.Chunkdata.TryGetValue(LodTree.ParentOf(ChunkCoord, ChunkCoord.LodLevel + 1), out var parent)
                    ? parent.PlainOctants.Of(ChunkCoord) : null;
                newChunk = context.Provider.Settings.IsSmoothLevel(ChunkCoord.LodLevel)
                    ? context.TerrainGen.GenerateSmoothChunk(ChunkCoord, context.Provider, solid, context.Provider.Side)
                    : context.TerrainGen.GenerateChunk(ChunkCoord, context.Provider, solid, context.Provider.Side);
                context.Provider.Metrics.GeneratedFromTree(System.Diagnostics.Stopwatch.GetTimestamp() - start);
            }
            context.Provider.Metrics.Generated();
            if (!(published = context.Provider.TryPublishChunkData(ChunkCoord, _generation, newChunk))) return;

            // A far chunk meshes from its own samples; its neighbors do not wait for it.
            if (newChunk.MeshesAlone)
            {
                if (context.Provider.ReserveFirstMesh(ChunkCoord, newChunk) is { } request) new MeshGenerateJob(request, context.Provider).Execute(context);
            }
            else OnChunkDataGenerated(context.Provider, ChunkCoord);
        }
        finally
        {
            // Publishing already ended the request.
            if (!published) context.Provider.CompleteChunkRequest(ChunkCoord, _generation);
        }
    }

    public void Discard(JobContext? context) => context?.Provider.CompleteChunkRequest(ChunkCoord, _generation);
    
    /// <summary>Requests remeshing for the generated chunk and any neighbors whose meshes may now be ready.</summary>
    public void OnChunkDataGenerated(ChunkProvider provider, ChunkCoord coord)
    {
        TryQueueForMeshing(provider, coord);

        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y, coord.Z, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y, coord.Z, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y + 1, coord.Z, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y - 1, coord.Z, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y, coord.Z - 1, coord.LodLevel));
        // Twelve edge neighbors
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y + 1, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y + 1, coord.Z - 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y - 1, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X, coord.Y - 1, coord.Z - 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y, coord.Z - 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y, coord.Z - 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y + 1, coord.Z, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y - 1, coord.Z, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y + 1, coord.Z, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y - 1, coord.Z, coord.LodLevel));
        // Eight corner neighbors
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y + 1, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y + 1, coord.Z - 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y - 1, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X + 1, coord.Y - 1, coord.Z - 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y + 1, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y + 1, coord.Z - 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y - 1, coord.Z + 1, coord.LodLevel));
        TryQueueForMeshing(provider, new ChunkCoord(coord.X - 1, coord.Y - 1, coord.Z - 1, coord.LodLevel));
    }
    
    private void TryQueueForMeshing(ChunkProvider provider, ChunkCoord coord) => provider.RemeshChunk(coord);
}
