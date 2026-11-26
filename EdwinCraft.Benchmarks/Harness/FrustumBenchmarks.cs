using BenchmarkDotNet.Attributes;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Workloads;

namespace EdwinCraft.Benchmarks.Harness;

[ScenarioFamily("frustum")]
public class FrustumBenchmarks
{
    public IEnumerable<string> Cases => WorkloadCatalog.FrustumCases;
    [ParamsSource(nameof(Cases))] public string Scenario { get; set; } = null!;
    private FrustumWorkload _workload = null!;

    [GlobalSetup]
    public void Setup()
    {
        _workload = new FrustumWorkload(Scenario);
        int visible = _workload.CountVisible();
        if (visible != _workload.CountVisibleReference()) throw new InvalidOperationException("Incorrect visible chunk count");
        RunEvidence.Child(GetType(), Scenario, input: new { distance = FrustumWorkload.Distance(Scenario), count = _workload.Count,
            coordinates = _workload.Fingerprint() }, outputFingerprint: visible.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Benchmark(Description = "CullAllChunks")]
    public int CullAllChunks() => _workload.CountVisible();
}
