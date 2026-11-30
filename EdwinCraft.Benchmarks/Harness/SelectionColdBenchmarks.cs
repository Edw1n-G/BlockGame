using EdwinCraft.Core.Common;
using BenchmarkDotNet.Attributes;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Workloads;

namespace EdwinCraft.Benchmarks.Harness;

[ScenarioFamily("selection-cold")]
public class SelectionColdBenchmarks
{
    public IEnumerable<string> Cases => WorkloadCatalog.SelectionCases;
    [ParamsSource(nameof(Cases))] public string Scenario { get; set; } = null!;
    private ChunkCoord _center;
    private int _horizontal, _vertical;

    [GlobalSetup]
    public void Setup()
    {
        (_center, _horizontal, _vertical) = WorkloadCatalog.Selection(Scenario);
        RunEvidence.Child(GetType(), Scenario,
            outputFingerprint: OutputChecks.Selection(Populate()));
    }

    [Benchmark]
    public HashSet<ChunkCoord> Populate() => SelectionColdWorkload.Populate(_center, _horizontal, _vertical);
}
