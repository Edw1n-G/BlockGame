using EdwinCraft.Core.Diagnostics;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace EdwinCraft.Diagnostics;

public static class FrameBenchmarkCommand
{
    /// <summary>Runs what the command line asks for; true when that was all.</summary>
    /// <param name="run">The one run that this process shall do itself, or null.</param>
    public static bool Handle(string[] args, out FrameBenchmarkOptions? run)
    {
        run = null;
        if (args.Length == 0 || args[0] != "--benchmark") return false;
        var options = FrameBenchmarkOptions.Parse(args);
        if (options.Sweep != null)
        {
            RunSweep(options);
            return true;
        }
        if (options.Repeats == 1)
        {
            run = options;
            return false;
        }
        RunRepeats(options);
        return true;
    }

    /// <summary>Fixed render distances, each with its own repeats folder (<c>rd-NN</c>); no calibration.</summary>
    internal static void RunSweep(FrameBenchmarkOptions options, Func<FrameBenchmarkOptions, FrameBenchmarkSummary>? runChild = null)
    {
        Directory.CreateDirectory(options.Output);
        var results = new List<(int Distance, FrameBenchmarkSummary[] Runs)>();
        bool stopped = false;
        foreach (int distance in options.Sweep!)
        {
            Console.WriteLine($"Sweep: render distance {distance}...");
            var runs = RunRepeats(options with
            {
                RenderDistance = distance, Sweep = null,
                Output = Path.Combine(options.Output, $"rd-{distance:00}")
            }, stopped ? o => Failed(o, "Not run: an earlier distance failed") : runChild);
            results.Add((distance, runs));
            stopped |= runs.Any(r => !r.Valid);
            File.WriteAllText(Path.Combine(options.Output, "sweep.json"),
                JsonSerializer.Serialize(results.Select(r => new { r.Distance, r.Runs }), BenchmarkEvidence.Json));
        }
    }

    internal static FrameBenchmarkSummary[] RunRepeats(FrameBenchmarkOptions options, Func<FrameBenchmarkOptions, FrameBenchmarkSummary>? runChild = null)
    {
        Directory.CreateDirectory(options.Output);
        var runs = new List<FrameBenchmarkSummary>();
        for (int i = 1; i <= options.Repeats; i++)
        {
            var child = options with { Output = Path.Combine(options.Output, $"run-{i:00}") };
            FrameBenchmarkSummary run;
            try { run = (runChild ?? RunChild)(child); }
            catch (Exception ex) { run = Failed(child, ex.Message); }
            runs.Add(run);
            File.WriteAllText(Path.Combine(options.Output, "repeats.json"), JsonSerializer.Serialize(runs, BenchmarkEvidence.Json));
            if (!run.Valid) { System.Environment.ExitCode = 2; break; }
        }
        return runs.ToArray();
    }

    internal static FrameBenchmarkSummary RunChild(FrameBenchmarkOptions options)
    {
        var info = new ProcessStartInfo(System.Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(System.Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        string[] childArgs = ["--benchmark", "--render-distance", options.RenderDistance.ToString(CultureInfo.InvariantCulture),
            "--duration", options.Duration.ToString(CultureInfo.InvariantCulture), "--script", options.Script,
            "--frame-cap", options.FrameCapHz.ToString(CultureInfo.InvariantCulture),
            "--vertical-distance", options.VerticalRenderDistance.ToString(CultureInfo.InvariantCulture),
            "--view-distance", options.ViewDistance.ToString(CultureInfo.InvariantCulture), "--mode", options.Mode,
            "--world", options.World, "--output", options.Output, "--repeats", "1"];
        foreach (string arg in childArgs) info.ArgumentList.Add(arg);
        // Logs sit beside the child folder: the child requires an empty output directory.
        Directory.CreateDirectory(Path.GetDirectoryName(options.Output)!);
        using var stdout = File.Create(options.Output + ".stdout.log");
        using var stderr = File.Create(options.Output + ".stderr.log");
        using var process = Process.Start(info)!;
        Task output = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        Task error = process.StandardError.BaseStream.CopyToAsync(stderr);
        var clock = Stopwatch.StartNew();
        long memoryLimit = Math.Max(1024L * 1024 * 1024, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 2);
        string? stopped = null;
        long peak = 0;
        while (!process.WaitForExit(250))
        {
            long workingSet;
            try { process.Refresh(); workingSet = process.WorkingSet64; }
            // The run ended between the wait and the query; its own summary says how it went.
            catch (InvalidOperationException) { continue; }
            peak = Math.Max(peak, workingSet);
            if (workingSet > memoryLimit) stopped = $"Process exceeded the {memoryLimit / (1024d * 1024 * 1024):F1} GiB resident-memory limit (half of the runtime-reported total available memory)";
            if (clock.Elapsed.TotalSeconds > options.Duration + 120) stopped = "Process exceeded the warm-up/run/shutdown deadline";
            if (stopped != null) { process.Kill(entireProcessTree: true); process.WaitForExit(); break; }
        }
        Task.WaitAll(output, error);
        if (stopped != null) return Failed(options, stopped, peak, memoryLimit);
        string summary = Path.Combine(options.Output, "summary.json");
        if (!File.Exists(summary) || process.ExitCode is not (0 or 2))
            throw new InvalidOperationException($"Run failed (exit {process.ExitCode}); see {options.Output}.stderr.log");
        var result = JsonSerializer.Deserialize<FrameBenchmarkSummary>(File.ReadAllText(summary), BenchmarkEvidence.Json)
            ?? throw new InvalidDataException("Missing frame summary");
        result = result with { PeakWorkingSetBytes = peak, MemoryLimitBytes = memoryLimit };
        File.WriteAllText(summary, JsonSerializer.Serialize(result, BenchmarkEvidence.Json));
        return result;
    }
    private static FrameBenchmarkSummary Failed(FrameBenchmarkOptions options, string reason, long peak = 0, long limit = 0)
    {
        var summary = new FrameBenchmarkSummary
        {
            Header = BenchmarkEvidence.Capture(options.Mode, BenchmarkEvidence.EnvironmentInfo()),
            RenderDistance = options.RenderDistance, VerticalRenderDistance = options.VerticalRenderDistance,
            World = options.World, Workload = $"{options.Script}; rd={options.RenderDistance}; vertical={options.VerticalRenderDistance}",
            Environment = System.Runtime.InteropServices.RuntimeInformation.OSDescription, Graphics = "unavailable",
            FrameCapHz = options.FrameCapHz, DurationSeconds = options.Duration, InvalidReasons = [reason],
            PeakWorkingSetBytes = peak, MemoryLimitBytes = limit
        };
        Directory.CreateDirectory(options.Output);
        File.WriteAllText(Path.Combine(options.Output, "summary.json"), JsonSerializer.Serialize(summary, BenchmarkEvidence.Json));
        return summary;
    }
}
