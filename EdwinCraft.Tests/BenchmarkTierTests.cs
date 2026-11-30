using System.Text.Json;
using EdwinCraft.Benchmarks;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Harness;
using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Tests;

public sealed class BenchmarkTierTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("benchmark-tier-tests-");
    private static EvidenceHeader Header(string mode) => new(1, new string('a', 40), true, "harness", mode, "environment", "reference");
    private static FrameBenchmarkSummary Frame() => new()
    {
        Header = Header("Measure"), Workload = "test", Environment = "test", Graphics = "test",
        MeasuredSeconds = 30, DurationSeconds = 30, FrameP50Ms = 10, FrameP95Ms = 12, FrameP99Ms = 15,
        RenderDistance = 12, WarmupSeconds = 2, FirstDrawnTerrainSeconds = 1, InvalidReasons = []
    };
    private static MemoryRun Memory(long bytes = 100) => new(3, Header("Census"), "workload",
        [new("surface", JsonSerializer.SerializeToElement(new { x = 0, y = -58, z = 0 }), 12, 7153, 1, 0, 0, bytes, 100, "logical")]);

    [Theory]
    [InlineData("0")]
    [InlineData("501")]
    [InlineData("1000")]
    [InlineData("-1")]
    public void FrameTestsAlwaysEnforceMaximum500Fps(string cap)
    {
        var options = EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]);
        Assert.Equal(500, options.Settings().FrameRate);
        Assert.Throws<ArgumentException>(() => EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12", "--frame-cap", cap]));
        Assert.Throws<ArgumentException>(() => (options with { FrameCapHz = int.Parse(cap) }).Settings());
        Assert.True((Frame() with { FrameP50Ms = 2.001 }).CapLimited);
    }

    [Theory]
    [InlineData("cap")]
    [InlineData("harness")]
    [InlineData("dirty")]
    [InlineData("environment")]
    [InlineData("legacy")]
    [InlineData("mode")]
    [InlineData("missing-load")]
    public void FrameEvidenceCannotPassWithInvalidProvenanceOrCap(string mutation)
    {
        var a = Frame();
        var b = mutation switch
        {
            "cap" => a with { FrameP50Ms = 1.001 },
            "harness" => a with { Header = a.Header with { HarnessTree = "changed" } },
            "dirty" => a with { Header = a.Header with { EngineClean = false } },
            "environment" => a with { Header = a.Header with { EnvironmentFingerprint = "other" } },
            "legacy" => a with { SchemaVersion = 2 },
            "mode" => a with { Header = a.Header with { Mode = "Smoke" } },
            _ => a with { FirstDrawnTerrainSeconds = null }
        };
        Assert.Equal(3, FrameComparison.Compare([a,a,a,a,a], [b,b,b], new("reference", "environment")).GateExitCode);
    }

    [Theory]
    [InlineData(4, true, 3)]
    [InlineData(5, false, 3)]
    [InlineData(5, true, 0)]
    public void FrameGateRequiresFiveBaselineRepeatsAndReference(int count, bool reference, int code)
    {
        var a = Frame();
        Assert.Equal(code, FrameComparison.Compare(Enumerable.Repeat(a, count).ToArray(), [a,a,a],
            reference ? new("reference", "environment") : null).GateExitCode);
    }

    [Theory]
    [InlineData(false, null, 3)]
    [InlineData(false, "", 3)]
    [InlineData(false, "other", 3)]
    [InlineData(false, "environment", 0)]
    [InlineData(true, null, 3)]
    [InlineData(true, "", 3)]
    [InlineData(true, "other", 3)]
    [InlineData(true, "environment", 0)]
    public void FrameCommandsRequireMatchingReference(bool sweep, string? fingerprint, int expected)
    {
        string baseline = Path.Combine(_directory.FullName, "baseline");
        string candidate = Path.Combine(_directory.FullName, "candidate");
        foreach (var (root, count) in new[] { (baseline, 5), (candidate, 3) })
        {
            string runs = sweep ? Path.Combine(root, "rd-12") : root;
            Directory.CreateDirectory(runs);
            if (sweep) File.WriteAllText(Path.Combine(root, "sweep.json"), "[]");
            for (int i = 0; i < count; i++)
            {
                string run = Directory.CreateDirectory(Path.Combine(runs, $"run-{i:00}")).FullName;
                EvidenceJson.Write(Path.Combine(run, "summary.json"), Frame());
            }
        }
        string reference = Path.Combine(_directory.FullName, "reference.json");
        if (fingerprint != null) EvidenceJson.Write(reference, new FrameReference("reference", fingerprint));
        Assert.Equal(expected, BenchCli.Run(["frame", "compare", baseline, candidate, "--reference", reference]));
        // The revision runner uses this same entry point after collecting each pair.
        Assert.Equal(expected, BenchCli.CompareSaved("frame", baseline, candidate, null, reference));
    }

    [Theory]
    [InlineData(50, 0)]
    [InlineData(100, 0)]
    [InlineData(101, 2)]
    public void MemoryGateComparesExactPayload(long bytes, int code)
    {
        var report = MemoryComparison.Compare(Memory(), Memory(bytes));
        Assert.Equal(code, report.GateExitCode);
        Assert.Equal(bytes - 100d, report.Rows[0].Candidate - report.Rows[0].Baseline);
    }

    [Theory]
    [InlineData("fingerprint")]
    [InlineData("region")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("workload")]
    [InlineData("dirty")]
    [InlineData("negative")]
    public void MemoryGateRejectsIncompatibleCensuses(string mutation)
    {
        var a = Memory();
        var b = mutation switch
        {
            "fingerprint" => a with { Rows = [a.Rows[0] with { LogicalFingerprint = "different" }] },
            "region" => a with { Rows = [a.Rows[0] with { Radius = 13 }] },
            "missing" => a with { Rows = [] },
            "duplicate" => a with { Rows = [a.Rows[0], a.Rows[0]] },
            "workload" => a with { WorkloadFingerprint = "changed" },
            "dirty" => a with { Header = a.Header with { EngineClean = false } },
            _ => Memory(-1)
        };
        Assert.Equal(3, MemoryComparison.Compare(a, b).GateExitCode);
    }

    [Fact]
    public void MemoryCliAndRecordProduceTablesWithoutOverwritingEvidence()
    {
        string a = Path.Combine(_directory.FullName, "baseline.json"), b = Path.Combine(_directory.FullName, "candidate.json");
        string report = Path.Combine(_directory.FullName, "comparison.json"), entry = Path.Combine(_directory.FullName, "entry.md");
        EvidenceJson.Write(a, Memory()); EvidenceJson.Write(b, Memory(50));
        Assert.Equal(0, BenchCli.Run(["memory", "compare", a, b, "--output", report]));
        Assert.Equal(0, BenchCli.Run(["record", report, "--output", entry, "--change", "Storage trial", "--decision", "accepted"]));
        string text = File.ReadAllText(entry);
        Assert.Contains("-50.00%", text); Assert.Contains("Storage trial", text);
        Assert.DoesNotContain(_directory.FullName, text);
        Assert.Equal(1, BenchCli.Run(["memory", "compare", a, b, "--output", report]));
        Assert.Equal(1, BenchCli.Run(["record", report, "--output", entry]));
    }

    [Fact]
    public void MissingSweepDistancesCannotDisappearFromTheGate()
    {
        string a = Path.Combine(_directory.FullName, "sweep-a"), b = Path.Combine(_directory.FullName, "sweep-b");
        Directory.CreateDirectory(Path.Combine(a, "rd-14")); Directory.CreateDirectory(Path.Combine(b, "rd-16"));
        File.WriteAllText(Path.Combine(a, "sweep.json"), "[]"); File.WriteAllText(Path.Combine(b, "sweep.json"), "[]");
        string output = Path.Combine(_directory.FullName, "sweep-comparison.json");
        Assert.Equal(3, BenchCli.Run(["frame", "compare", a, b, "--output", output]));
        Assert.Contains("distance sets differ", File.ReadAllText(output));
    }

    [Fact]
    public void CpuHistoryIncludesAllocationValuesAndDoesNotInventTestCounts()
    {
        var report = Comparator.Compare(ControlFixtures.Run("positive-before"), ControlFixtures.Run("positive-after"), calibration: true);
        string json = Path.Combine(_directory.FullName, "cpu.json"), markdown = Path.Combine(_directory.FullName, "cpu.md");
        EvidenceJson.Write(json, report);
        Assert.Equal(0, BenchCli.Run(["record", json, "--output", markdown, "--change", "CPU trial", "--decision", "accepted with limitations"]));
        string text = File.ReadAllText(markdown);
        Assert.Contains("4096", text);
        Assert.Contains("-97.00%", text);
        Assert.Contains("not recorded", text);
        Assert.DoesNotContain(_directory.FullName, text);
    }

    [Fact]
    public void LegacyCensusIsIndeterminateAndZeroPayloadHasNoInventedPercentage()
    {
        string old = Path.Combine(_directory.FullName, "old.json");
        File.WriteAllText(old, "{\"version\":2,\"rows\":[]}");
        Assert.Equal(3, MemoryComparison.Compare(MemoryComparison.Read(old), Memory()).GateExitCode);
        Assert.Contains("n/a", TierReports.Markdown(MemoryComparison.Compare(Memory(0), Memory(0))));
    }

    [Fact]
    public void FrameRevisionRunnerAlternatesSweepsAndUsesAsymmetricRepeats()
    {
        var commands = new List<string[]>();
        string output = Path.Combine(_directory.FullName, "runner");
        string Fake(string exe, string cwd, string? log, int timeout, params string[] args)
        {
            commands.Add(args);
            if (args[0] == "rev-parse") return args.Contains("--show-toplevel") ? _directory.FullName : new string('a', 40);
            if (args[0] == "worktree" && args[1] == "add")
            {
                string checkout = args[^2];
                Directory.CreateDirectory(Path.Combine(checkout, "EdwinCraft.Benchmarks"));
                File.WriteAllText(Path.Combine(checkout, "EdwinCraft.sln"), "");
                File.WriteAllText(Path.Combine(checkout, "EdwinCraft.Benchmarks/EdwinCraft.Benchmarks.csproj"), "");
            }
            if (args[0] == "run")
            {
                string folder = args[Array.IndexOf(args, "--output") + 1];
                int repeats = int.Parse(args[Array.IndexOf(args, "--repeats") + 1]);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "sweep.json"), "[]");
                for (int i = 1; i <= repeats; i++)
                {
                    string dir = Path.Combine(folder, "rd-12", $"run-{i:00}"); Directory.CreateDirectory(dir);
                    EvidenceJson.Write(Path.Combine(dir, "summary.json"), Frame());
                }
            }
            return "";
        }
        string reference = Path.Combine(_directory.FullName, "reference.json");
        EvidenceJson.Write(reference, new FrameReference("reference", "environment"));
        Assert.Equal(0, RevisionComparison.Run(["revisions", "--tier", "frame", "--baseline", "main", "--candidate", "HEAD",
            "--sweep", "12", "--reference", reference, "--output", output], Fake));
        var runs = commands.Where(c => c[0] == "run").ToArray();
        Assert.Equal(new[] { "5", "3", "3", "5" }, runs.Select(c => c[Array.IndexOf(c, "--repeats") + 1]));
        Assert.All(runs, c => Assert.Contains("--no-build", c));
        Assert.Equal(2, commands.Count(c => c[0] == "test"));
        Assert.Equal(2, commands.Count(c => c[0] == "worktree" && c[1] == "remove"));
    }

    public void Dispose() => _directory.Delete(true);
}
