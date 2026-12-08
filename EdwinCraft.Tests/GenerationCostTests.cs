using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Tests;

public class GenerationCostTests
{
    [Fact]
    public void AverageIsWorkerTimePerGeneratedChunkBetweenReadings()
    {
        var metrics = new ChunkPipelineMetrics();
        var start = metrics.GenerationCost;
        long twoMs = System.Diagnostics.Stopwatch.Frequency / 500;
        metrics.GeneratedFromTree(twoMs);
        metrics.GeneratedFromTree(twoMs * 2);
        Assert.Equal(3.0, ChunkPipelineMetrics.MillisecondsPerChunk(start, metrics.GenerationCost)!.Value, 6);
    }

    [Fact]
    public void NoChunksMeansNoAverage()
    {
        var metrics = new ChunkPipelineMetrics();
        Assert.Null(ChunkPipelineMetrics.MillisecondsPerChunk(metrics.GenerationCost, metrics.GenerationCost));
    }
}
