using System.Text.Json;
using EdwinCraft.Core.Diagnostics;

namespace EdwinCraft.Benchmarks.Comparison;

public sealed record MemoryRow(string Name, JsonElement Center, int Radius, int Count, int Arrays, int Air, int Uniform,
    long BlockPayloadBytes, long RetainedManagedBytes, string LogicalFingerprint);
public sealed record MemoryRun(int SchemaVersion, EvidenceHeader Header, string WorkloadFingerprint, MemoryRow[] Rows);

public static class MemoryComparison
{
    public static MemoryRun Read(string path)
    {
        var run = TierReports.Read<MemoryRun>(Directory.Exists(path) ? Path.Combine(path, "chunk-memory.json") : path);
        return run with { Header = run.Header ?? EvidenceHeader.Unknown, Rows = run.Rows ?? [] };
    }

    public static TierComparison Compare(MemoryRun baseline, MemoryRun candidate)
    {
        var warnings = TierReports.IdentityWarnings(baseline.Header, candidate.Header, "Census").ToList();
        if (baseline.SchemaVersion != 3 || candidate.SchemaVersion != 3 || string.IsNullOrWhiteSpace(baseline.WorkloadFingerprint) ||
            baseline.WorkloadFingerprint != candidate.WorkloadFingerprint) warnings.Add("Census schema or workload differs");
        var rows = new List<TierRow>();
        foreach (string name in baseline.Rows.Select(r => r.Name).Union(candidate.Rows.Select(r => r.Name)).Order())
        {
            var a = baseline.Rows.Where(r => r.Name == name).ToArray();
            var b = candidate.Rows.Where(r => r.Name == name).ToArray();
            string? reason = null;
            if (a.Length != 1 || b.Length != 1) reason = "Missing or duplicate region";
            else if (a[0].Count != b[0].Count || a[0].Radius != b[0].Radius ||
                EvidenceJson.Canonical(a[0].Center) != EvidenceJson.Canonical(b[0].Center) ||
                string.IsNullOrWhiteSpace(a[0].LogicalFingerprint) || a[0].LogicalFingerprint != b[0].LogicalFingerprint)
                reason = "Region or logical fingerprints differ";
            else if (a[0].Count <= 0 || a[0].Radius <= 0 || a[0].BlockPayloadBytes < 0 || b[0].BlockPayloadBytes < 0)
                reason = "Invalid census values";
            if (reason != null) warnings.Add(name + ": " + reason);
            bool increase = reason == null && b[0].BlockPayloadBytes > a[0].BlockPayloadBytes;
            rows.Add(new(name, "retained block bytes", a.Length == 1 ? a[0].BlockPayloadBytes : null,
                b.Length == 1 ? b[0].BlockPayloadBytes : null, reason != null ? "indeterminate" : increase ? "fail" : "pass",
                reason ?? "Matching logical content; excludes object overhead, meshes, GPU, RSS; GC heap delta is approximate"));
        }
        int code = warnings.Count > 0 || rows.Count == 0 ? 3 : rows.Any(r => r.Verdict == "fail") ? 2 : 0;
        return new("B", baseline.Header, candidate.Header, code, warnings.ToArray(), rows.ToArray());
    }
}
