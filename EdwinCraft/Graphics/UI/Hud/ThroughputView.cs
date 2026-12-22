using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Terrain.Chunks;
using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Debug overlay: chunks per second, queue lengths and costs, sampled once a second.</summary>
internal sealed class ThroughputView(ChunkProvider provider) : IUiElement
{
    private readonly System.Diagnostics.Stopwatch _throughputClock = System.Diagnostics.Stopwatch.StartNew();
    private PipelineCounts _previousCounts;
    private (long Chunks, long Ticks) _previousCost;
    private double? _lastGenerationMs;
    private (long Chunks, long Ticks) _previousUploadCost;
    private double? _lastUploadMs;
    private double _lastThroughput;
    private string _throughputText = "Chunk throughput: collecting...";

    public void Draw(Context ctx)
    {
        double now = _throughputClock.Elapsed.TotalSeconds;
        if (now - _lastThroughput >= 1)
        {
            var counts = provider.Metrics.Snapshot();
            var delta = counts - _previousCounts;
            double seconds = now - _lastThroughput;
            var queues = provider.JobScheduler!.QueueDepths;
            var cost = provider.Metrics.GenerationCost;
            // Worker time per generated chunk: how expensive the current node tree is (shown while chunks generate).
            if (ChunkPipelineMetrics.MillisecondsPerChunk(_previousCost, cost) is { } ms) _lastGenerationMs = ms;
            // Graphics-thread time per uploaded mesh, including any driver stall.
            var uploadCost = provider.Metrics.UploadCost;
            if (ChunkPipelineMetrics.MillisecondsPerChunk(_previousUploadCost, uploadCost) is { } uploadMs) _lastUploadMs = uploadMs;
            _throughputText = $"Chunks/s  gen {delta.Generated / seconds:F0}  mesh {delta.Meshed / seconds:F0}  upload {delta.Uploaded / seconds:F0}\nQueues  gen {queues.Generation}  mesh {queues.Mesh + provider.PendingMeshRequests.Count}  upload {provider.UploadQueue.Count}  far mesh {provider.FarPendingMeshRequests.Count}  far upload {provider.FarUploadQueue.Count}" +
                (_lastGenerationMs is { } last ? $"\nGeneration  {last:F2} ms per chunk" : "") +
                (_lastUploadMs is { } lastUpload ? $"\nUpload  {lastUpload * 1000:F1} µs per chunk" : "") +
                EditLatencyText(provider.Metrics.EditLatency);
            _previousCounts = counts; _previousCost = cost; _previousUploadCost = uploadCost; _lastThroughput = now;
        }
        new Egui.Containers.Area("ChunkThroughput")
            .Anchor(Align2.LeftBottom, new EVec2(10, -10))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.Black }
                .Show(ui, content => { content.SetWidth(350); content.Label(_throughputText); }));
    }

    /// <summary>Block edit until the remeshed chunks are on screen: latest and session average and worst.</summary>
    private static string EditLatencyText((long Chunks, long Ticks, long LastTicks, long MaxTicks) edits)
    {
        if (edits.Chunks == 0) return "";
        double toMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return $"\nEdit to visible  {edits.LastTicks * toMs:F0} ms  (avg {edits.Ticks * toMs / edits.Chunks:F0}, max {edits.MaxTicks * toMs:F0})";
    }
}
