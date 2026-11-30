using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Benchmarks.Comparison;

public sealed record FrameReference(string MachineLabel, string EnvironmentFingerprint);

public static class FrameComparison
{
    public static TierComparison Compare(FrameBenchmarkSummary[] baseline, FrameBenchmarkSummary[] candidate,
        FrameReference? reference)
    {
        if (baseline.Length == 0 || candidate.Length == 0) throw new InvalidDataException("No frame runs");
        var warnings = baseline.SelectMany(b => candidate.SelectMany(c => FrameBenchmarkReport.CompareWarnings(b, c))).Distinct().ToList();
        bool referenceMatches = reference != null && !string.IsNullOrWhiteSpace(reference.EnvironmentFingerprint) &&
            baseline.Concat(candidate).All(r => r.Header.EnvironmentFingerprint == reference.EnvironmentFingerprint);
        if (!referenceMatches) warnings.Add("INFORMATIONAL: environment is not the established reference machine/driver/OS/runtime");
        int code = Evaluate(baseline, candidate);
        if (code == 3) warnings.Add("Frame evidence is indeterminate: inspect validity, provenance, repeat count, 5% spread, work/coverage and cap flags");
        if (baseline.Length < 5 || candidate.Length < 3) { warnings.Add("Baseline requires five repeats; candidate requires three"); code = 3; }
        if (!referenceMatches) code = 3;
        int frameCode = code;
        int gpuCode = referenceMatches ? EvaluateGpu(baseline, candidate) : 3;
        warnings.Add($"GPU rendering: {ComparisonGate.Verdict(gpuCode)}; frame pacing: {ComparisonGate.Verdict(frameCode)}. GPU changes do not establish an FPS gain.");
        if (gpuCode == 3) warnings.Add("GPU evidence requires schema v5, matching timer scope, complete positive samples, >=30 s Measure runs, five/three repeats, <=5% GPU repeat spread and the reference environment; inspect workload/validity/provenance too.");
        // A GPU regression is actionable even at the cap. GPU success cannot turn capped
        // frame intervals into a passing end-to-end frame gate.
        if (gpuCode == 2) code = 2;
        int distance = baseline[0].RenderDistance;
        var rows = FrameBenchmarkReport.Metrics.Select(m => new TierRow($"rd-{distance:00}: {m.Name}", m.Name,
            Finite(FrameMetrics.Percentile(baseline.Select(m.Get), .5)),
            Finite(FrameMetrics.Percentile(candidate.Select(m.Get), .5)), ComparisonGate.Verdict(frameCode),
            baseline.Concat(candidate).Any(r => r.CapLimited) ? "CAP-LIMITED" : "")).Concat(
            FrameBenchmarkReport.GpuMetrics.Select(m =>
            {
                double b = FrameMetrics.Percentile(baseline.Select(m.Get), .5);
                double c = FrameMetrics.Percentile(candidate.Select(m.Get), .5);
                string verdict = gpuCode == 3 ? "indeterminate" : c > b * 1.05 ? "regressed" : c < b * .95 ? "improved" : "within budget";
                return new TierRow($"rd-{distance:00}: {m.Name}", m.Name, Finite(b), Finite(c), verdict,
                    "GPU elapsed clear + renderer; excludes swap/cap wait; not an FPS verdict");
            })).Append(new TierRow($"rd-{distance:00}: CPU render p95 (ms)", "ms",
                Finite(FrameMetrics.Percentile(baseline.Select(r => r.RenderCpuP95Ms), .5)),
                Finite(FrameMetrics.Percentile(candidate.Select(r => r.RenderCpuP95Ms), .5)), "informational", "CPU submission and driver stalls; no CPU render gate")).ToArray();
        return new("C", baseline[0].Header, candidate[0].Header, code, warnings.ToArray(), rows)
        {
            Context = new { distance, baselineRepeats = baseline.Length, candidateRepeats = candidate.Length,
                baseline[0].Graphics, baseline[0].Environment, baselineEnvironment = baseline[0].EnvironmentInfo, candidateEnvironment = candidate[0].EnvironmentInfo, baseline[0].World, baseline[0].Workload,
                baseline[0].DurationSeconds, reference = reference?.MachineLabel,
                frameGateExitCode = frameCode, gpuGateExitCode = gpuCode,
                baselineGpuSamples = baseline.Select(r => new { r.Frames, r.GpuSamples, r.GpuDroppedSamples, r.GpuPendingSamples, r.GpuTimingMethod }),
                candidateGpuSamples = candidate.Select(r => new { r.Frames, r.GpuSamples, r.GpuDroppedSamples, r.GpuPendingSamples, r.GpuTimingMethod }) }
        };
    }

    private static double? Finite(double value) => double.IsFinite(value) ? value : null;

    public static int Run(string baseline, string candidate, string? output, string referencePath)
    {
        var reference = File.Exists(referencePath) ? TierReports.Read<FrameReference>(referencePath) : null;
        return TierReports.Write(Compare(FrameBenchmarkReport.ReadRuns(baseline), FrameBenchmarkReport.ReadRuns(candidate), reference), output);
    }
    private static int Evaluate(FrameBenchmarkSummary[] baseline, FrameBenchmarkSummary[] candidate)
    {
        if (baseline.Length < 5 || candidate.Length < 3) return 3;
        var all = baseline.Concat(candidate).ToArray();
        if (all.Any(r => r.SchemaVersion != 5 || !r.Header.IsVerified ||
            !double.IsFinite(r.FrameCapHz) || r.FrameCapHz < 1 || r.FrameCapHz > 500 ||
            !double.IsFinite(r.MeasuredSeconds) || r.MeasuredSeconds <= 0 ||
            !double.IsFinite(r.Distance) || r.Distance < 0 ||
            r.MeanResidentFraction > 1 || r.MeanDrawnFraction > 1 ||
            FrameBenchmarkReport.Metrics.Any(m => !double.IsFinite(m.Get(r)) || m.Get(r) < 0))) return 3;
        if (baseline.Select(r => r.Header.EngineRevision).Distinct().Count() != 1 || candidate.Select(r => r.Header.EngineRevision).Distinct().Count() != 1) return 3;
        if (all.Any(r => FrameBenchmarkReport.CompareWarnings(baseline[0], r).Length > 0)) return 3;
        foreach (var (_, selector) in FrameBenchmarkReport.Metrics.Take(3))
        {
            if (baseline.Any(r => selector(r) <= 0) || candidate.Any(r => selector(r) <= 0) ||
                FrameMetrics.RelativeSpread(baseline.Select(selector)) > .05 ||
                FrameMetrics.RelativeSpread(candidate.Select(selector)) > .05) return 3;
        }
        return FrameBenchmarkReport.Metrics.Take(3).Any(m => FrameMetrics.Percentile(candidate.Select(m.Get), .5) >
            FrameMetrics.Percentile(baseline.Select(m.Get), .5) * 1.05) ? 2 : 0;
    }

    private static int EvaluateGpu(FrameBenchmarkSummary[] baseline, FrameBenchmarkSummary[] candidate)
    {
        if (baseline.Length < 5 || candidate.Length < 3) return 3;
        var all = baseline.Concat(candidate).ToArray();
        if (baseline.Select(r => r.Header.EngineRevision).Distinct().Count() != 1 ||
            candidate.Select(r => r.Header.EngineRevision).Distinct().Count() != 1) return 3;
        if (all.Any(r => FrameBenchmarkReport.CompareWarnings(baseline[0], r, includeFrameCap: false).Length > 0 ||
            r.SchemaVersion != 5 || r.GpuTimingMethod != FrameBenchmarkSummary.CurrentGpuTimingMethod ||
            r.Frames < 30 || r.GpuSamples != r.Frames || r.GpuDroppedSamples != 0 || r.GpuPendingSamples != 0 ||
            !double.IsFinite(r.DurationSeconds) || r.DurationSeconds < 30 ||
            !double.IsFinite(r.MeasuredSeconds) || Math.Abs(r.MeasuredSeconds - r.DurationSeconds) > r.DurationSeconds * .05 ||
            !double.IsFinite(r.FrameCapHz) || r.FrameCapHz < 1 || r.FrameCapHz > 500 ||
            !double.IsFinite(r.Distance) || r.Distance < 0 ||
            r.MeanResidentFraction > 1 || r.MeanDrawnFraction <= 0 || r.MeanDrawnFraction > 1 ||
            FrameBenchmarkReport.Metrics.Any(m => !double.IsFinite(m.Get(r)) || m.Get(r) < 0) ||
            FrameBenchmarkReport.GpuMetrics.Any(m => !double.IsFinite(m.Get(r)) || m.Get(r) <= 0) ||
            r.RenderGpuP50Ms > r.RenderGpuP95Ms || r.RenderGpuP95Ms > r.RenderGpuP99Ms)) return 3;
        foreach (var (_, get) in FrameBenchmarkReport.GpuMetrics)
            if (FrameMetrics.RelativeSpread(baseline.Select(get)) > .05 || FrameMetrics.RelativeSpread(candidate.Select(get)) > .05)
                return 3;
        return FrameBenchmarkReport.GpuMetrics.Any(m => FrameMetrics.Percentile(candidate.Select(m.Get), .5) >
            FrameMetrics.Percentile(baseline.Select(m.Get), .5) * 1.05) ? 2 : 0;
    }
}
