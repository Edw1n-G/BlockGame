using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Benchmarks.Comparison;
using BenchmarkDotNet.Attributes;

namespace EdwinCraft.Benchmarks.Harness;

[ScenarioFamily("selection-movement")]
public class SelectionDeltaBenchmarks
{
    public IEnumerable<string> Cases => SelectionMovementWorkload.Cases;
    [ParamsSource(nameof(Cases))] public string Scenario { get; set; } = null!;
    private SelectionDeltaWorkload _workload = null!;
    [GlobalSetup] public void Setup()
    {
        _workload = new(Scenario); _ = _workload.Run();
        RunEvidence.Child(GetType(), Scenario, input: new { version = SelectionMovementWorkload.Version, scenario = Scenario,
            horizontal = 20, vertical = 15, transitions = SelectionMovementWorkload.Path(Scenario).Length,
            unit = "one closed movement path; selection + set difference + active-set updates; provider/tasks/locks excluded", algorithm = "incremental column intervals; warmed bounded scratch and active set" },outputFingerprint:OutputChecks.Selection(_workload.Snapshot()));
    }
    [Benchmark] public long PlanAndApplyPath() => _workload.Run();
}

// A measured regression control, never a production baseline or worker optimization target.
[ScenarioFamily("selection-full","control")]
public class SelectionSlowControlBenchmarks
{
    [Params("typical")] public string Scenario { get; set; } = null!;
    private readonly BenchmarkDotNet.Engines.Consumer _consumer=new();
    private EdwinCraft.Core.Common.ChunkCoord _center;
    private int _horizontal,_vertical;
    [GlobalSetup] public void Setup()
    {
        (_center,_horizontal,_vertical)=WorkloadCatalog.Selection(Scenario);
        RunEvidence.Child(GetType(),Scenario,input:new {control="deliberate extra consumed calculation"},outputFingerprint:OutputChecks.Selection(WorkloadCatalog.Select(_center,_horizontal,_vertical)));
    }
    [Benchmark] public HashSet<EdwinCraft.Core.Common.ChunkCoord> CalculateAndAllocateSet()
    {
        _consumer.Consume(WorkloadCatalog.Select(_center,_horizontal,_vertical));
        return WorkloadCatalog.Select(_center,_horizontal,_vertical);
    }
}
