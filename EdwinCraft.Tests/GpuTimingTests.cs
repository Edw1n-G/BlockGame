using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Diagnostics;

namespace EdwinCraft.Tests;

public sealed class GpuTimingTests
{
    [Fact]
    public void DelayedQueriesRetainFrameIdentityAndNeverReadBeforeReady()
    {
        var queries = new Queries();
        using var timer = new GpuFrameTimer(queries, 2);
        var metrics = new FrameMetrics(4, 1, 1);
        timer.Begin(0); timer.End(); metrics.Frame(new(1, 2, .2));
        timer.Begin(1); timer.End(); metrics.Frame(new(2, 2, .2));
        timer.Poll(metrics.GpuTime);
        Assert.Equal(0, queries.Reads);
        timer.Begin(2); timer.End(); metrics.Frame(new(3, 2, .2));
        Assert.Equal(1, timer.Dropped);
        Assert.Equal(2, queries.Begins);
        queries.Ready = true;
        timer.Poll(metrics.GpuTime);
        Assert.Equal(0, timer.Pending);
        Assert.Equal(5_000d, metrics.Frames[0].RenderGpuMs); // Exercises values beyond 32 bits.
        Assert.Equal(5_000d, metrics.Frames[1].RenderGpuMs);
        Assert.Null(metrics.Frames[2].RenderGpuMs);
        timer.Begin(3); timer.End(); metrics.Frame(new(4, 2, .2));
        timer.Poll(metrics.GpuTime);
        Assert.Equal(5_000d, metrics.Frames[3].RenderGpuMs);
        Assert.Throws<InvalidOperationException>(() => metrics.GpuTime(0, 1));
        Assert.Throws<InvalidOperationException>(() => metrics.GpuTime(4, 1));
    }

    [Fact]
    public void UnsupportedTimersIssueNoQueriesAndDisposalClosesActiveQueriesOnce()
    {
        var unsupported = new Queries { Supported = false };
        using (var timer = new GpuFrameTimer(unsupported))
        {
            timer.Begin(0); timer.End(); timer.Poll((_, _) => Assert.Fail("Unexpected result"));
            Assert.Equal(0, timer.Pending);
            Assert.Equal(0, unsupported.Created);
        }
        var queries = new Queries();
        var active = new GpuFrameTimer(queries, 2);
        active.Begin(0);
        active.Dispose(); active.Dispose();
        Assert.Equal(1, queries.Ends);
        Assert.Equal(2, queries.Deleted);
    }

    [Theory]
    [InlineData(.8, "improved", 3)]
    [InlineData(1, "within budget", 3)]
    [InlineData(1.2, "regressed", 2)]
    public void CappedGpuComparisonsCanDetectChangesWithoutClaimingFpsImprovement(double factor, string verdict, int exit)
    {
        var baseline = Summary();
        var candidate = baseline with { RenderGpuP50Ms = .5 * factor, RenderGpuP95Ms = .7 * factor, RenderGpuP99Ms = .9 * factor };
        var report = Compare(baseline, candidate);
        Assert.Equal(exit, report.GateExitCode);
        Assert.All(report.Rows.Where(r => r.Scenario.Contains("GPU render")), r => Assert.Equal(verdict, r.Verdict));
        Assert.All(report.Rows.Where(r => r.Scenario.Contains("Frame p")), r => Assert.Equal("indeterminate", r.Verdict));
        Assert.Contains("not an FPS verdict", TierReports.Markdown(report));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("pending")]
    [InlineData("dropped")]
    [InlineData("unsupported")]
    [InlineData("zero")]
    [InlineData("nan")]
    [InlineData("infinite")]
    [InlineData("legacy")]
    [InlineData("scope")]
    [InlineData("dirty")]
    [InlineData("smoke")]
    [InlineData("short")]
    [InlineData("coverage")]
    [InlineData("work")]
    [InlineData("degraded")]
    [InlineData("invalid")]
    [InlineData("harness")]
    [InlineData("environment")]
    [InlineData("cap")]
    public void IncompleteOrIncomparableEvidenceCannotEstablishGpuImprovement(string mutation)
    {
        var a = Summary();
        var b = mutation switch
        {
            "missing" => a with { GpuSamples = a.Frames - 1 },
            "pending" => a with { GpuPendingSamples = 1 },
            "dropped" => a with { GpuDroppedSamples = 1 },
            "unsupported" => a with { GpuTimingMethod = "unavailable", RenderGpuP50Ms = null },
            "zero" => a with { RenderGpuP50Ms = 0 },
            "nan" => a with { RenderGpuP50Ms = double.NaN },
            "infinite" => a with { RenderGpuP50Ms = double.PositiveInfinity },
            "legacy" => a with { SchemaVersion = 4 },
            "scope" => a with { GpuTimingMethod = "draw-only" },
            "dirty" => a with { Header = a.Header with { EngineClean = false } },
            "smoke" => a with { Header = a.Header with { Mode = "Smoke" } },
            "short" => a with { DurationSeconds = 5, MeasuredSeconds = 5 },
            "coverage" => a with { MeanDrawnFraction = .1 },
            "work" => a with { Counts = new(100, 100, 100, 100) },
            "degraded" => a with { DegradedReasons = ["update starvation"] },
            "invalid" => a with { InvalidReasons = ["interrupted"] },
            "harness" => a with { Header = a.Header with { HarnessTree = "other" } },
            "environment" => a with { Header = a.Header with { EnvironmentFingerprint = "other" } },
            _ => a with { FrameCapHz = 501 }
        };
        Assert.All(Compare(a, b).Rows.Where(r => r.Scenario.Contains("GPU render")), r => Assert.Equal("indeterminate", r.Verdict));
    }

    [Fact]
    public void GpuGateRequiresReferenceRepeatsAndStableGpuTimings()
    {
        var a = Summary();
        TierComparison[] reports =
        [
            FrameComparison.Compare([a,a,a,a,a], [a,a,a], null),
            FrameComparison.Compare([a,a,a,a], [a,a,a], new("test", "env")),
            FrameComparison.Compare([a,a,a,a,a], [a,a], new("test", "env")),
            FrameComparison.Compare([a,a,a,a,a], [a,a,a with { RenderGpuP95Ms = .8 }], new("test", "env"))
        ];
        foreach (var report in reports)
            Assert.All(report.Rows.Where(r => r.Scenario.Contains("GPU render")), r => Assert.Equal("indeterminate", r.Verdict));
    }

    private static TierComparison Compare(FrameBenchmarkSummary a, FrameBenchmarkSummary b) =>
        FrameComparison.Compare([a,a,a,a,a], [b,b,b], new("test", "env"));

    private static FrameBenchmarkSummary Summary() => new()
    {
        Header = new(1, new string('a', 40), true, "harness", "Measure", "env", "test"),
        Workload = "test", Environment = "test", Graphics = "test", InvalidReasons = [],
        DurationSeconds = 30, MeasuredSeconds = 30, Frames = 15000, Updates = 1800,
        FrameP50Ms = 2, FrameP95Ms = 2.01, FrameP99Ms = 2.02,
        FirstDrawnTerrainSeconds = 1, MeanDrawnFraction = .5, MeanResidentFraction = .9,
        GpuTimingMethod = FrameBenchmarkSummary.CurrentGpuTimingMethod, GpuSamples = 15000,
        RenderGpuP50Ms = .5, RenderGpuP95Ms = .7, RenderGpuP99Ms = .9
    };

    private sealed class Queries : IGpuTimerQueries
    {
        public bool Supported { get; init; } = true;
        public bool Ready { get; set; }
        public int Created, Deleted, Reads, Begins, Ends;
        public uint Create() => (uint)++Created;
        public void Begin(uint query) => Begins++;
        public void End() => Ends++;
        public bool Available(uint query) => Ready;
        public ulong ReadNanoseconds(uint query)
        {
            Assert.True(Ready);
            Reads++;
            return 5_000_000_000;
        }
        public void Delete(uint query) => Deleted++;
    }
}
