using EdwinCraft.Benchmarks.Workloads;

namespace EdwinCraft.Benchmarks.Harness;

internal static class SelectionCapacityReport
{
    public static int Run(string[] args)
    {
        if (args.Length != 3 || args[1] != "--output")
            throw new ArgumentException("selection-capacity --output <new-directory>");
        string output = Path.GetFullPath(args[2]);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Output must be new or empty");
        Directory.CreateDirectory(output);

        var start = SelectionMovementWorkload.Start;
        var expected = WorkloadCatalog.Select(start.Center, start.Horizontal, start.Vertical);
        var rows = SelectionMovementWorkload.Cases.Select(scenario =>
        {
            var workload = new SelectionDeltaWorkload(scenario);
            var initial = workload.Capacity();
            workload.Run();
            var warmed = workload.Capacity();
            workload.Run();
            var active = workload.Snapshot();
            if (!expected.SetEquals(active)) throw new InvalidOperationException($"Incorrect final selection for {scenario}");
            return new { scenario, contract = ScenarioContracts.Create("selection-movement", scenario),
                initial, warmed, afterWarmPath = workload.Capacity(), outputFingerprint = OutputChecks.Selection(active) };
        }).ToArray();
        string path = Path.Combine(output, "selection-capacity.json");
        RunEvidence.WriteJson(path, new { version = 1, source = RunEvidence.SourceIdentity(), host = RunEvidence.RuntimeIdentity(),
            unit = "coordinate slots per collection", rows });
        Console.WriteLine(path);
        return 0;
    }
}
