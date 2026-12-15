namespace EdwinCraft.Core.Diagnostics;

public sealed record FrameBenchmarkSummary
{
    public const string CurrentGpuTimingMethod = "GL_TIME_ELAPSED/clear-render/v1";
    public int SchemaVersion { get; init; } = 5;
    public EvidenceHeader Header { get; init; } = EvidenceHeader.Unknown;
    public long PeakWorkingSetBytes { get; init; }
    public long MemoryLimitBytes { get; init; }
    public double FrameCapHz { get; init; } = 500;
    public double? FirstDrawnTerrainSeconds { get; init; }
    public bool CapLimited => FrameCapHz > 0 && FrameP50Ms <= 1000 / FrameCapHz * 1.05;
    public int RenderDistance { get; init; }
    public int VerticalRenderDistance { get; init; }
    public string World { get; init; } = "terrain";
    public required string Workload { get; init; }
    public required string Environment { get; init; }
    public System.Text.Json.JsonElement? EnvironmentInfo { get; init; }
    public required string Graphics { get; init; }
    public double DurationSeconds { get; init; }
    public double MeasuredSeconds { get; init; }
    public double WarmupSeconds { get; init; }
    public int Frames { get; init; }
    public int Updates { get; init; }
    public double FrameP50Ms { get; init; }
    public double FrameP95Ms { get; init; }
    public double FrameP99Ms { get; init; }
    public double FrameMaxMs { get; init; }
    public double RenderCpuP50Ms { get; init; }
    public double RenderCpuP95Ms { get; init; }
    /// <summary>Indirect terrain draw commands per measured frame.</summary>
    public double MeanDrawCommands { get; init; }
    /// <summary>Face records (8 bytes each) submitted to the vertex shader per measured frame.</summary>
    public double MeanDrawnFaces { get; init; }
    public string GpuTimingMethod { get; init; } = "unavailable";
    public int GpuSamples { get; init; }
    public int GpuDroppedSamples { get; init; }
    public int GpuPendingSamples { get; init; }
    public double? RenderGpuP50Ms { get; init; }
    public double? RenderGpuP95Ms { get; init; }
    public double? RenderGpuP99Ms { get; init; }
    public double MaxUpdateGapMs { get; init; }
    public double LongestUpdateHitchMs { get; init; }
    public double Distance { get; init; }
    public double ExpectedDistance { get; init; }
    public PipelineCounts Counts { get; init; }
    public double MeanDrawnFraction { get; init; }
    public double MeanResidentFraction { get; init; }
    public required string[] InvalidReasons { get; init; }
    public string[] DegradedReasons { get; init; } = [];
    public bool Valid => InvalidReasons.Length == 0;
}

