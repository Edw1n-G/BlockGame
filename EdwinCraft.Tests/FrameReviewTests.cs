using System.Text.Json;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Diagnostics;

namespace EdwinCraft.Tests;

public sealed class FrameReviewTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("frame-review-");

    [Fact]
    public void DefaultsUseVisibleWorldIndependentVerticalDistanceAndSmokeMode()
    {
        var options = FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "24"]);
        Assert.Equal("checkerboard", options.World);
        Assert.Equal("Smoke", options.Mode);
        Assert.Equal(15, options.Settings().VerticalRenderDistance);
        Assert.Equal(24, options.Settings().RenderDistance);
        var explicitOptions = FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "24", "--vertical-distance", "10", "--mode", "Measure"]);
        Assert.Equal(10, explicitOptions.Settings().VerticalRenderDistance);
        Assert.Equal("Measure", explicitOptions.Mode);
        Assert.Throws<ArgumentException>(() => FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "24", "--mode", "Measure", "--duration", "5"]));
    }

    [Fact]
    public void OutputMustNotDirtyTheRepositoryBetweenRepeats()
    {
        string root = _directory.FullName;
        BenchmarkOutput.ValidateWithinRepository(Path.Combine(root, "artifacts", "run"), root);
        BenchmarkOutput.ValidateWithinRepository(Path.Combine(root, "..", "external-run"), root);
        Assert.Throws<ArgumentException>(() => BenchmarkOutput.ValidateWithinRepository(Path.Combine(root, "results"), root));
        Assert.Throws<ArgumentException>(() => BenchmarkOutput.ValidateWithinRepository(Path.Combine(root, "artifacts-other"), root));
        Assert.Throws<ArgumentException>(() => BenchmarkOutput.ValidateWithinRepository(Path.Combine(root, "artifacts", "..", "results"), root));
    }

    [Fact]
    public void WatchdogFailurePreservesCompletedDistanceAndRecordsUnattemptedDistances()
    {
        int exit = Environment.ExitCode, calls = 0;
        try
        {
            var options = new FrameBenchmarkOptions(18, 5, "fly-sweep", _directory.FullName, 1, Sweep: [18,20,22]);
            FrameBenchmarkCommand.RunSweep(options, o =>
            {
                calls++;
                if (o.RenderDistance == 20) throw new InvalidOperationException("Memory watchdog stopped child");
                return new() { Workload = "test", Environment = "test", Graphics = "test", RenderDistance = o.RenderDistance, InvalidReasons = [] };
            });
            Assert.Equal(2, calls);
            using var sweep = JsonDocument.Parse(File.ReadAllText(Path.Combine(_directory.FullName, "sweep.json")));
            Assert.Equal(3, sweep.RootElement.GetArrayLength());
            Assert.True(sweep.RootElement[0].GetProperty("runs")[0].GetProperty("valid").GetBoolean());
            Assert.False(sweep.RootElement[1].GetProperty("runs")[0].GetProperty("valid").GetBoolean());
            Assert.Contains("Not run", File.ReadAllText(Path.Combine(_directory.FullName, "rd-22", "repeats.json")));
            string failed = File.ReadAllText(Path.Combine(_directory.FullName, "rd-20", "run-01", "summary.json"));
            Assert.Contains("Memory watchdog", failed);
            Assert.DoesNotContain("\"revision\"", failed);
            Assert.Contains("\"mode\": \"Smoke\"", failed);
        }
        finally { Environment.ExitCode = exit; }
    }

    [Fact]
    public void CoverageCountsResidentAndSubmittedTerrainSeparately()
    {
        var coverage = new FrameCoverage { Region = new(new(0,0,0,0), ChunkSelectionShape.Create(5,5)!) };
        coverage.Reset();
        bool target = coverage.Visit(new(0,0,0,0));
        Assert.True(target);
        Assert.False(coverage.Visit(new(50,50,50,0)));
        Assert.Equal(1, coverage.Resident);
        Assert.Equal(0, coverage.Drawn);
        coverage.Submit(target);
        Assert.Equal(1, coverage.Drawn);
        coverage.Reset();
        Assert.Equal(0, coverage.Resident);
        Assert.Equal(0, coverage.Drawn);
    }

    [Fact]
    public void WorkerConfigurationIsExplicitAndUpdateRateIndependentOfFrameCap()
    {
        var workers = new CoreAvailability(2);
        Assert.Equal(2, workers.GetCores());
        Assert.Throws<ArgumentOutOfRangeException>(() => new CoreAvailability(0));
        var settings = new GameSettings { UpdateRate = 60 };
        settings.SetFrameRate(500);
        Assert.Equal(60, settings.Clone().UpdateRate);
    }

    public void Dispose() => _directory.Delete(true);
}
