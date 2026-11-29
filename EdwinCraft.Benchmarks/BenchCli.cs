using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Harness;
using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Benchmarks;

/// <summary>Shared commands. Existing evidence paths are compared; other operands resolve as Git revisions.</summary>
public static class BenchCli
{
    public static int Run(string[] args)
    {
        try
        {
            if (args.FirstOrDefault() == "bench")
                args = args[1..];
            if (args.FirstOrDefault() == "validate-controls")
                return ComparisonCli.Run(args);
            if (args.Length >= 2 && args[0] == "memory" && args[1] == "selection-capacity")
                return SelectionCapacityReport.Run(["selection-capacity", .. args[2..]]);
            if (args.FirstOrDefault() == "record")
                return HistoryRecord.Run(args[1..]);
            if (args.Length < 2 || args[0] is not ("cpu" or "frame" or "memory"))
                throw new ArgumentException("bench <cpu|frame|memory> <run|compare> ...; bench record ...");
            string tier = args[0];
            if (args[1] == "run")
                return tier switch
                {
                    "cpu" => HarnessRunner.Run(args[2..]),
                    "memory" => ChunkMemoryReport.Run(["chunk-memory", .. args[2..]]),
                    _ => throw new ArgumentException("Produce frame runs with EdwinCraft --benchmark --sweep <distances>; compare using bench frame compare")
                };
            if (args[1] != "compare" || args.Length < 4)
                throw new ArgumentException("bench <tier> compare <baseline path or ref> <candidate path or ref> [--output report.json]");
            bool a = File.Exists(args[2]) || Directory.Exists(args[2]), b = File.Exists(args[3]) || Directory.Exists(args[3]);
            if (a != b)
                throw new ArgumentException("Both operands must be saved evidence or both Git revisions");
            if (!a)
                return RevisionComparison.Run(["revisions", "--tier", tier, "--baseline", args[2], "--candidate", args[3], .. args[4..]]);
            string? output = null;
            string reference = "docs/benchmark-reference.json";
            for (int i = 4; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length)
                    throw new ArgumentException("Missing option value");
                switch (args[i])
                {
                    case "--output":
                        output = args[i + 1];
                        break;
                    case "--reference":
                        reference = args[i + 1];
                        break;
                    default:
                        throw new ArgumentException("Unknown saved-comparison option " + args[i]);
                }
            }
            return CompareSaved(tier, args[2], args[3], output, reference);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    internal static int CompareSaved(string tier, string baseline, string candidate, string? output, string reference)
    {
        if (tier == "cpu")
            return ComparisonCli.Run(output == null ? ["compare", baseline, candidate] : ["compare", baseline, candidate, output]);
        if (tier == "memory")
            return TierReports.Write(MemoryComparison.Compare(
            MemoryComparison.Read(baseline), MemoryComparison.Read(candidate)), output);
        if (!File.Exists(Path.Combine(baseline, "sweep.json")) && !File.Exists(Path.Combine(candidate, "sweep.json")))
            return FrameComparison.Run(baseline, candidate, output, reference);
        // Compare the union, so missing distances cannot silently disappear from the verdict.
        string[] Distances(string path) => Directory.GetDirectories(path, "rd-*").Select(Path.GetFileName).Cast<string>().Order().ToArray();
        string[] a = Distances(baseline), b = Distances(candidate);
        if (a.Length == 0 || !a.SequenceEqual(b))
            return TierReports.Write(new("C", EvidenceHeader.Unknown, EvidenceHeader.Unknown, 3, ["Sweep distance sets differ or are empty"], []), output);
        FrameReference? profile = File.Exists(reference) ? TierReports.Read<FrameReference>(reference) : null;
        var reports = a.Select(d => FrameComparison.Compare(FrameBenchmarkReport.ReadRuns(Path.Combine(baseline, d)),
            FrameBenchmarkReport.ReadRuns(Path.Combine(candidate, d)), profile)).ToArray();
        return TierReports.Write(new("C", reports[0].Baseline, reports[0].Candidate,
            ComparisonGate.Combine(reports.Select(r => r.GateExitCode)), reports.SelectMany(r => r.Warnings).Distinct().ToArray(),
            reports.SelectMany(r => r.Rows).ToArray())
        {
            Context = reports.Select(r => r.Context).ToArray()
        }, output);
    }
}
