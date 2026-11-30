using BenchmarkDotNet.Attributes;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Workloads;

namespace EdwinCraft.Benchmarks.Harness;

public abstract class RequestorBenchmark
{
    protected abstract bool Burst { get; }
    public abstract string Scenario { get; set; }
    private RequestorWorkload _workload = null!;

    [GlobalSetup]
    public void CheckOutput()
    {
        using var sample = new RequestorWorkload(Burst);
        sample.Run();
        RunEvidence.Child(GetType(), Scenario, input: new { RequestorWorkload.Horizontal, RequestorWorkload.Vertical },
            outputFingerprint: sample.Validate());
    }

    [IterationSetup] public void CreateEmptyRequestor() => _workload = new RequestorWorkload(Burst);
    [Benchmark] public void NotifyAndWaitForCommit() => _workload.Run();
    [IterationCleanup] public void Cleanup() => _workload.Dispose();
}

[ScenarioFamily("requestor-cold")]
public class RequestorColdBenchmarks : RequestorBenchmark
{
    protected override bool Burst => false;
    [Params("origin")] public override string Scenario { get; set; } = null!;
}

[ScenarioFamily("requestor-coalescing")]
public class RequestorCoalescingBenchmarks : RequestorBenchmark
{
    protected override bool Burst => true;
    [Params("diagonal-burst")] public override string Scenario { get; set; } = null!;
}
