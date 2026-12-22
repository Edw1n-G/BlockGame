using EdwinCraft.Core.Diagnostics;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Terrain.Selection;

namespace EdwinCraft.Diagnostics;

/// <summary>One cold process, one game entry. All methods run on the window thread.</summary>
public sealed class FrameBenchmarkRun
{
    public static FrameBenchmarkOptions? Options { get; set; }
    private readonly FrameBenchmarkOptions _options;
    private readonly FrameMetrics _metrics;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ChunkSelectionShape _shape;
    private readonly EvidenceHeader _header;
    private readonly JsonElement _environment;
    private double? _firstDrawnTerrain;
    private readonly string _graphics;
    private readonly string _workload;
    private double _start = -1, _lastUpdate, _lastFrame, _nextSample = 1;
    private int _stableFrames;
    private long _drawCommands, _drawFaces;
    private PipelineCounts _baseline;
    private GpuFrameTimer? _gpuTimer;
    private readonly Action<int, double> _recordGpuTime;
    private double? _measurementEnd;
    private StreamingSample? _finalSample;
    private bool _finalRequestorFailed;
    public ScriptedMovementInput Input { get; }
    public bool Finished { get; private set; }
    public bool Started => _start >= 0;
    public bool MeasurementComplete => _measurementEnd.HasValue;
    public FrameBenchmarkRun(FrameBenchmarkOptions options, GameSettings settings, string graphics)
    {
        _options = options; _graphics = graphics;
        Input = new(options.Duration);
        _metrics = new((int)(options.Duration * Math.Max(1000, options.FrameCapHz * 2) + 100), (int)(options.Duration * ScriptedMovementInput.NominalUpdatesPerSecond * 4 + 100), (int)options.Duration + 3);
        _recordGpuTime = _metrics.GpuTime;
        _shape = ChunkSelectionShape.Create(settings.RenderDistance, settings.VerticalRenderDistance)!;
        _environment = JsonSerializer.SerializeToElement(BenchmarkEvidence.EnvironmentInfo(graphics), BenchmarkEvidence.Json);
        _header = BenchmarkEvidence.Capture(options.Mode, _environment, AppContext.BaseDirectory);
        _workload = FormattableString.Invariant($"{options.Script}/v{ScriptedMovementInput.Version}; duration={options.Duration}; seed={settings.Seed}; start={ScriptedMovementInput.StartPosition.X},{ScriptedMovementInput.StartPosition.Y},{ScriptedMovementInput.StartPosition.Z}; yaw={ScriptedMovementInput.StartYawDegrees}; pitch={options.PitchDegrees}; speed={settings.PlayerMoveSpeed}; yawRate={ScriptedMovementInput.YawDegreesPerSecond}; rd={settings.RenderDistance}; vertical={settings.VerticalRenderDistance}; vsync=false; antialiasing={settings.Antialiasing}; cap={options.FrameCapHz}; updates={ScriptedMovementInput.NominalUpdatesPerSecond}; size={options.WindowSize.Width}x{options.WindowSize.Height}; overlay=false; meshLimit={settings.MaxChunkMeshesInRam}; workers={EdwinCraft.Core.Common.CoreAvailability.GetTaskCores()}; warmup=initial-streaming-settled-30-consecutive-under-50ms; worldName={options.World}; mapSize={settings.MapSize}; viewDistance={(settings.Lod ? settings.ViewDistance : 0)}; lodDistance={settings.Lod1Distance}; grass={settings.GrassDistance}; world={settings.Worldtype}");
    }
    internal ChunkSelectionRegion Region(Camera camera) => new(camera.GetChunkCoord(camera.Position), _shape);

    internal void AttachGpuTimer(GpuFrameTimer timer) => _gpuTimer = timer;
    internal void BeginGpuFrame()
    {
        _gpuTimer?.Poll(_recordGpuTime);
        if (Started && !MeasurementComplete && !Finished) _gpuTimer?.Begin(_metrics.FrameCount);
    }
    internal void EndGpuFrame() => _gpuTimer?.End();
    internal void DisposeGpuTimer() => _gpuTimer?.Dispose();

    // Drain on subsequent capped render callbacks, without rendering more measured work or
    // blocking on the driver. Freeze CPU/streaming evidence before this bounded tail phase.
    internal bool DrainGpuResults(ChunkProvider provider)
    {
        if (!MeasurementComplete) return false;
        _gpuTimer?.Poll(_recordGpuTime);
        if (_gpuTimer == null || _gpuTimer.Pending == 0 || _clock.Elapsed.TotalSeconds - _measurementEnd!.Value >= 2)
            Finish(provider, _finalSample!.Value.Resident, _finalSample.Value.Drawn, _finalRequestorFailed);
        return true;
    }

    public void Update(PlayerMovement movement, Camera camera)
    {
        if (!Started || Finished || MeasurementComplete) return;
        double elapsed = _clock.Elapsed.TotalSeconds - _start;
        // No catch-up after the deadline: a starved loop must not fabricate movement.
        if (elapsed >= _options.Duration) return;
        _metrics.Update(elapsed);
        double dt = elapsed - _lastUpdate;
        _lastUpdate = elapsed;
        Vector3 before = camera.Position;
        movement.MovementUpdate(dt);
        _metrics.Distance += Vector3.Distance(before, camera.Position);
    }

    /// <summary>Terrain draw commands and face records submitted this frame. Call before <see cref="EndFrame"/>.</summary>
    internal void DrawWork(long commands, long faces)
    {
        if (!Started || MeasurementComplete || Finished) return;
        _drawCommands += commands;
        _drawFaces += faces;
    }

    public void EndFrame(double interval, double renderCpuMs, ChunkProvider provider, int resident, int drawn, bool requestorFailed, bool selectionSettled)
    {
        if (Finished) return;
        double now = _clock.Elapsed.TotalSeconds;
        if (drawn > 0) _firstDrawnTerrain ??= now;
        if (!Started)
        {
            var queues = provider.JobScheduler!.QueueDepths;
            var counts = provider.Metrics.Snapshot();
            bool settled = selectionSettled && counts.Requested == counts.Generated && queues == (0, 0) &&
                provider.PendingMeshRequests.IsEmpty && provider.QueuedForMeshing.IsEmpty && provider.UploadQueue.IsEmpty && provider.FarUploadQueue.IsEmpty;
            _stableFrames = settled && interval > 0 && interval < .05 ? _stableFrames + 1 : 0;
            if (_stableFrames >= 30)
            {
                _start = now; _baseline = provider.Metrics.Snapshot();
                _metrics.Sample(Sample(0, provider, resident, drawn));
            }
            else if (now >= 60) Finish(provider, resident, drawn, requestorFailed, "Warm-up timed out before initial streaming settled and 30 consecutive frames under 50 ms");
            return;
        }
        double elapsed = now - _start;
        _metrics.Frame(new(elapsed, (elapsed - _lastFrame) * 1000, renderCpuMs));
        _lastFrame = elapsed;
        if (elapsed >= _nextSample)
        {
            _metrics.Sample(Sample(elapsed, provider, resident, drawn));
            _nextSample = Math.Floor(elapsed) + 1;
        }
        if (elapsed >= _options.Duration)
        {
            _measurementEnd = now;
            _finalSample = Sample(elapsed, provider, resident, drawn);
            _finalRequestorFailed = requestorFailed;
        }
    }

    private StreamingSample Sample(double elapsed, ChunkProvider provider, int resident, int drawn)
    {
        var queues = provider.JobScheduler!.QueueDepths;
        return new(elapsed, provider.Metrics.Snapshot() - _baseline, queues.Generation,
            queues.Mesh + provider.PendingMeshRequests.Count, provider.UploadQueue.Count, _shape.Count, resident, drawn);
    }

    public void Abort(ChunkProvider provider) { if (!Finished) Finish(provider, 0, 0, false, "Run interrupted before completion"); }

    private void Finish(ChunkProvider provider, int resident, int drawn, bool requestorFailed, string? failure = null)
    {
        if (Finished) return;
        Finished = true;
        double elapsed = Started ? (_measurementEnd ?? _clock.Elapsed.TotalSeconds) - _start : 0;
        if (Started) _metrics.Sample(_finalSample ?? Sample(elapsed, provider, resident, drawn));
        var reasons = new List<string>();
        var degraded = new List<string>();
        if (failure != null) reasons.Add(failure);
        if (_metrics.Overflow) reasons.Add("Preallocated recording buffer overflow");
        if (_metrics.FrameCount < 30) reasons.Add("Fewer than 30 measured frames");
        if (_metrics.UpdateCount < _options.Duration * ScriptedMovementInput.NominalUpdatesPerSecond * .9) degraded.Add("Degraded: fewer than 90% of expected 60 Hz updates");
        double expected = provider.Settings.PlayerMoveSpeed * _options.Duration;
        if (Math.Abs(_metrics.Distance - expected) > expected * .05) reasons.Add("Path distance differs from speed × duration by over 5%");
        if (elapsed > _options.Duration * 1.05) reasons.Add("Wall-clock duration overshot by over 5%");
        if (requestorFailed || provider.JobScheduler!.Failures.Count > 0) reasons.Add("Chunk pipeline failure");
        var frames = _metrics.Frames.ToArray();
        var gpuTimes = frames.Where(f => f.RenderGpuMs.HasValue).Select(f => f.RenderGpuMs!.Value).ToArray();
        var streaming = _metrics.Streaming.ToArray();
        if (!streaming.Any(s => s.Drawn > 0)) reasons.Add("No target terrain was drawn; empty-scene timing is not rendering performance evidence");
        double maxGap = _metrics.MaxUpdateGapMs(elapsed);
        var summary = new FrameBenchmarkSummary
        {
            Workload = _workload, Header = _header,
            FirstDrawnTerrainSeconds = _firstDrawnTerrain, FrameCapHz = _options.FrameCapHz,
            RenderDistance = _options.RenderDistance, VerticalRenderDistance = _options.VerticalRenderDistance, World = _options.World,
            Environment = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}; {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}; CPUs={System.Environment.ProcessorCount}; runtime={System.Environment.Version}; CPU={System.Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")}",
            EnvironmentInfo = _environment, Graphics = _graphics, DurationSeconds = _options.Duration, MeasuredSeconds = elapsed,
            WarmupSeconds = Started ? _start : _clock.Elapsed.TotalSeconds,
            Frames = frames.Length, Updates = _metrics.UpdateCount,
            FrameP50Ms = FrameMetrics.Percentile(frames.Select(f => f.IntervalMs), .5),
            FrameP95Ms = FrameMetrics.Percentile(frames.Select(f => f.IntervalMs), .95),
            FrameP99Ms = FrameMetrics.Percentile(frames.Select(f => f.IntervalMs), .99),
            FrameMaxMs = frames.Length == 0 ? 0 : frames.Max(f => f.IntervalMs),
            RenderCpuP50Ms = FrameMetrics.Percentile(frames.Select(f => f.RenderCpuMs), .5),
            MeanDrawCommands = frames.Length == 0 ? 0 : (double)_drawCommands / frames.Length,
            MeanDrawnFaces = frames.Length == 0 ? 0 : (double)_drawFaces / frames.Length,
            RenderCpuP95Ms = FrameMetrics.Percentile(frames.Select(f => f.RenderCpuMs), .95),
            GpuTimingMethod = _gpuTimer?.Supported == true ? GpuFrameTimer.Method : "unavailable",
            GpuSamples = gpuTimes.Length, GpuDroppedSamples = _gpuTimer?.Dropped ?? 0,
            GpuPendingSamples = _gpuTimer?.Pending ?? 0,
            RenderGpuP50Ms = gpuTimes.Length == 0 ? null : FrameMetrics.Percentile(gpuTimes, .5),
            RenderGpuP95Ms = gpuTimes.Length == 0 ? null : FrameMetrics.Percentile(gpuTimes, .95),
            RenderGpuP99Ms = gpuTimes.Length == 0 ? null : FrameMetrics.Percentile(gpuTimes, .99),
            MaxUpdateGapMs = maxGap, LongestUpdateHitchMs = Math.Max(0, maxGap - 1000d / ScriptedMovementInput.NominalUpdatesPerSecond),
            Distance = _metrics.Distance, ExpectedDistance = expected,
            Counts = Started ? _finalSample?.Counts ?? provider.Metrics.Snapshot() - _baseline : default,
            MeanDrawnFraction = streaming.Length == 0 ? 0 : streaming.Average(s => s.DrawnFraction),
            MeanResidentFraction = streaming.Length == 0 ? 0 : streaming.Average(s => s.ResidentFraction),
            InvalidReasons = reasons.ToArray(), DegradedReasons = degraded.ToArray()
        };
        Directory.CreateDirectory(_options.Output);
        File.WriteAllText(Path.Combine(_options.Output, "summary.json"), JsonSerializer.Serialize(summary, BenchmarkEvidence.Json));
        using (var csv = new StreamWriter(Path.Combine(_options.Output, "frames.csv")))
        {
            csv.WriteLine("seconds,interval_ms,render_cpu_ms,render_gpu_ms");
            foreach (var f in frames) csv.WriteLine(FormattableString.Invariant($"{f.Seconds:R},{f.IntervalMs:R},{f.RenderCpuMs:R},{f.RenderGpuMs:R}"));
        }
        using (var csv = new StreamWriter(Path.Combine(_options.Output, "updates.csv")))
        {
            csv.WriteLine("seconds");
            foreach (double t in _metrics.Updates) csv.WriteLine(t.ToString("R", CultureInfo.InvariantCulture));
        }
        using (var csv = new StreamWriter(Path.Combine(_options.Output, "streaming.csv")))
        {
            csv.WriteLine("seconds,requested,generated,meshed,uploaded,generation_queue,mesh_queue,upload_queue,target,resident,drawn,resident_fraction,drawn_fraction,selection_commits,selection_rollbacks");
            foreach (var s in streaming) csv.WriteLine(FormattableString.Invariant($"{s.Seconds:R},{s.Counts.Requested},{s.Counts.Generated},{s.Counts.Meshed},{s.Counts.Uploaded},{s.GenerationQueue},{s.MeshQueue},{s.UploadQueue},{s.Target},{s.Resident},{s.Drawn},{s.ResidentFraction:R},{s.DrawnFraction:R},{s.Counts.SelectionCommits},{s.Counts.SelectionRollbacks}"));
        }
        Console.WriteLine($"Frame benchmark: {_options.Output} ({(!summary.Valid ? "invalid" : degraded.Count > 0 ? "degraded" : "valid")})");
        if (!summary.Valid) System.Environment.ExitCode = 2;
    }
}
