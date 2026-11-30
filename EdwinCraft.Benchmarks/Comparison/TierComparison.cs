using System.Text.Json;
using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Benchmarks.Comparison;

public sealed record TierRow(string Scenario, string Unit, double? Baseline, double? Candidate,
    string Verdict, string Detail)
{
    public double? PercentChange => Baseline is > 0 && Candidate is { } c ? (c / Baseline.Value - 1) * 100 : null;
}

public sealed record TierComparison(string Tier, EvidenceHeader Baseline, EvidenceHeader Candidate,
    int GateExitCode, string[] Warnings, TierRow[] Rows)
{
    public string Verdict => ComparisonGate.Verdict(GateExitCode);
    public object? Context { get; init; }
}

public static class TierReports
{
    public static string Percent(double? value) => value is { } number
        ? number.ToString("+0.00;-0.00;0.00", System.Globalization.CultureInfo.InvariantCulture) + "%" : "n/a";
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), EvidenceJson.Options)
        ?? throw new InvalidDataException($"Empty report: {path}");

    public static string[] IdentityWarnings(EvidenceHeader a, EvidenceHeader b, string mode) =>
        !a.IsVerified || !b.IsVerified || a.Mode != mode || b.Mode != mode ? ["Missing clean revision or valid evidence header/mode"] :
        a.HarnessTree != b.HarnessTree ? ["Harness trees differ; remeasure with a matching harness epoch"] :
        a.EnvironmentFingerprint != b.EnvironmentFingerprint ? ["Environment fingerprints differ"] : [];

    public static string Markdown(TierComparison report)
    {
        var text = new System.Text.StringBuilder($"### Tier {report.Tier}\n\nVerdict: **{report.Verdict}** (exit {report.GateExitCode}).\n\n" +
            $"Baseline: `{report.Baseline.EngineRevision}`; candidate: `{report.Candidate.EngineRevision}`.\n\n" +
            $"Harness: `{report.Baseline.HarnessTree}` / `{report.Candidate.HarnessTree}`.\n\n");
        foreach (string warning in report.Warnings) text.AppendLine($"> {warning}\n");
        text.AppendLine("| Scenario | Unit | Baseline | Candidate | Change | Verdict | Details |\n|---|---|---:|---:|---:|---|---|");
        foreach (var r in report.Rows)
            text.AppendLine(FormattableString.Invariant($"| {r.Scenario} | {r.Unit} | {r.Baseline:0.###} | {r.Candidate:0.###} | {Percent(r.PercentChange)} | {r.Verdict} | {r.Detail} |"));
        if (report.Context != null) text.AppendLine("\nContext: `" + JsonSerializer.Serialize(report.Context, EvidenceJson.Options).Replace("\n", " ").Replace("\r", "") + "`");
        return text.ToString();
    }

    public static int Write(TierComparison report, string? path)
    {
        path = Path.GetFullPath(path ?? Path.Combine("artifacts", "comparisons", Guid.NewGuid().ToString("N"), "comparison.json"));
        if (File.Exists(path) || File.Exists(Path.ChangeExtension(path, ".md"))) throw new IOException("Comparison output already exists");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        EvidenceJson.Write(path, report);
        File.WriteAllText(Path.ChangeExtension(path, ".md"), Markdown(report));
        Console.WriteLine($"{report.Tier}: {report.Verdict} (exit {report.GateExitCode}); {path}");
        return report.GateExitCode;
    }
}
