using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Core.Jobs;

/// <summary>
/// Builds a loaded far chunk again after an edit below it was saved, and swaps the new data in. The old mesh
/// stays drawn until the new one is uploaded.
/// </summary>
public sealed class FarChunkRefreshJob(ChunkCoord coord, ChunkData old) : IJob
{
    public void Execute(JobContext context)
    {
        // Unloaded or already replaced meanwhile.
        if (!ReferenceEquals(context.Provider.GetChunkData(coord), old)) return;
        var data = old.IsSmooth
            ? context.TerrainGen.GenerateSmoothChunk(coord, context.Provider, side: context.Provider.Side)
            : context.TerrainGen.GenerateChunk(coord, context.Provider, side: context.Provider.Side);
        context.Provider.ReplaceFarChunkData(coord, old, data);
    }

    public void Discard(JobContext? context) { }
}
