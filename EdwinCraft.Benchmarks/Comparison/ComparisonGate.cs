namespace EdwinCraft.Benchmarks.Comparison;

public static class ComparisonGate
{
    public static string Verdict(int code) => code switch { 0 => "pass", 2 => "fail", 3 => "indeterminate", _ => "error" };
    public static int Combine(IEnumerable<int> codes)
    {
        int[] values = codes.ToArray();
        return values.Contains(1) ? 1 : values.Contains(2) ? 2 : values.Length > 0 && values.All(c => c == 0) ? 0 : 3;
    }
    // A pass means no detected regression, not proof of a speedup.
    public static int ExitCode(ComparisonReport report)
    {
        if (report.Rows.Length == 0 || report.Warnings.Length != 0) return 3;
        if (report.Rows.Any(r => r.Status == "regressed" || r.AllocationDeltaBytes > 0)) return 2;
        if (report.Rows.Any(r => r.Status == "not comparable" || r.AllocationDeltaBytes is null ||
            r.Reason == "Noisy or statistically flagged measurements")) return 3;
        return report.Rows.Any(r => r.Status == "improved" ||
            r.Reason == "Within practical drift/uncertainty budget") ? 0 : 3;
    }
}
