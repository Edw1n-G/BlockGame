using System.Text;
using System.Text.Json;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Benchmarks.Harness;

/// <summary>Generate reviewable Markdown from comparisons, never from hand-entered percentages.</summary>
public static class HistoryRecord
{
    public static int Run(string[] args)
    {
        string? output = null, change = null, decision = null, baselineTests = null, candidateTests = null;
        var inputs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) { inputs.Add(args[i]); continue; }
            if (i + 1 == args.Length) throw new ArgumentException("Missing record option value");
            string key = args[i++], value = args[i];
            switch (key)
            {
                case "--output": output = value; break;
                case "--change": change = value; break;
                case "--decision": decision = value; break;
                case "--baseline-tests": baselineTests = value; break;
                case "--candidate-tests": candidateTests = value; break;
                default: throw new ArgumentException("Unknown record option " + key);
            }
        }
        if (inputs.Count == 0 || output == null || string.IsNullOrWhiteSpace(change) || string.IsNullOrWhiteSpace(decision)) throw new ArgumentException("bench record <comparison.json> ... --output <entry.md> --change text --decision text");
        if (Path.GetExtension(output) != ".md" || File.Exists(output)) throw new IOException("Use a new Markdown output file");
        var text = new StringBuilder($"## Optimization — {DateTime.UtcNow:yyyy-MM-dd}\n\nWhat changed and why: {change}\n\n" +
            $"Full correctness tests: baseline {baselineTests ?? "not recorded"}; candidate {candidateTests ?? "not recorded"}.\n\n");
        var revisions = new HashSet<string>();
        foreach (string path in inputs) Append(path, text, revisions);
        if (revisions.Count != 1) throw new InvalidDataException("All entry comparisons must refer to the same baseline/candidate revisions");
        text.AppendLine($"\nDecision and evidence limitations: {decision}.\n");
        text.AppendLine("Cumulative drift: remeasure baseline against current at milestones; never add per-entry percentages. Review reset after 10 accepted entries or 20% cumulative change in a normal scenario.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, text.ToString());
        Console.WriteLine(output);
        return 0;
    }

    private static void Append(string path, StringBuilder text, HashSet<string> revisions)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (doc.RootElement.TryGetProperty("pairExitCodes", out _))
        {
            if (doc.RootElement.TryGetProperty("testCounts", out var counts))
                text.AppendLine($"\nFull suite results from worktree runner: `{counts.GetRawText()}`.\n");
            for (int pair = 1; pair <= 2; pair++)
            {
                text.AppendLine($"\nPair {pair} (independent samples)\n");
                Append(Path.Combine(Path.GetDirectoryName(path)!, $"pair-{pair}", "comparison.json"), text, revisions);
            }
            return;
        }
        if (doc.RootElement.TryGetProperty("tier", out _))
        {
            var report = TierReports.Read<TierComparison>(path);
            revisions.Add(report.Baseline.EngineRevision + "/" + report.Candidate.EngineRevision);
            text.AppendLine(TierReports.Markdown(report));
        }
        else
        {
            var report = TierReports.Read<ComparisonReport>(path);
            revisions.Add(report.BaselineRevision + "/" + report.CandidateRevision);
            text.AppendLine($"### Tier A\n\nBaseline: `{report.BaselineRevision}`; candidate: `{report.CandidateRevision}`.\n\n" +
                $"Harness: `{report.BaselineHarnessTree}` / `{report.CandidateHarnessTree}`. Verdict: **{ComparisonGate.Verdict(report.GateExitCode)}** (exit {report.GateExitCode}).\n");
            foreach (string warning in report.Warnings) text.AppendLine($"> {warning}\n");
            text.AppendLine("| Scenario | Unit | Baseline ns | Candidate ns | Change | Baseline B/op | Candidate B/op | Result | Reason |\n|---|---|---:|---:|---:|---:|---:|---|---|");
            foreach (var r in report.Rows) text.AppendLine(FormattableString.Invariant(
                $"| {r.ScenarioId} | {r.Contract?.Unit} | {r.BaselineNs:F3} | {r.CandidateNs:F3} | {TierReports.Percent(r.PercentChange)} | {r.BaselineBytesPerOperation} | {r.CandidateBytesPerOperation} | {r.Status} | {r.Reason} |"));
            text.AppendLine($"\nEnvironment: `{report.BaselineEnvironment}`.\n");
        }
    }
}
