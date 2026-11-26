using BenchmarkDotNet.Attributes;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Benchmarks.Harness;

[ScenarioFamily("scheduler")]
public class SchedulerBenchmarks
{
    public const int JobsPerBatch = 512;
    [Params("one-worker", "four-workers")] public string Scenario { get; set; } = null!;
    private WorkloadEnvironment _environment = null!;
    private ChunkProvider _provider = null!;
    private JobScheduler _scheduler = null!;
    private CountingJob[] _jobs = null!;
    private int _remaining;
    private long _batches;
    private TaskCompletionSource _completed = null!;

    private sealed class CountingJob(SchedulerBenchmarks owner) : IJob
    {
        public long Executions;
        public void Execute(JobContext context)
        {
            var completed = owner._completed;
            Interlocked.Increment(ref Executions);
            if (Interlocked.Decrement(ref owner._remaining) == 0) completed.SetResult();
        }
    }

    [GlobalSetup]
    public void Setup()
    {
        _environment = new();
        _provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance, settings: WorkloadCatalog.Settings());
        _scheduler = new JobScheduler();
        _jobs = Enumerable.Range(0, JobsPerBatch).Select(_ => new CountingJob(this)).ToArray();
        _scheduler.Start(Scenario == "one-worker" ? 1 : 4, new JobContext(_environment.Generator, _provider, _environment.Registry));
        EnqueueAndDrain();
        Validate();
        RunEvidence.Child(GetType(), Scenario, _environment, outputFingerprint: EvidenceJson.Fingerprint(_jobs.Select(j => j.Executions).ToArray()));
    }

    [Benchmark]
    public void EnqueueAndDrain()
    {
        _completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _remaining = JobsPerBatch;
        for (int i = 0; i < _jobs.Length; i++)
        {
            bool accepted = i % 2 == 0 ? _scheduler.EnqueueHigh(_jobs[i]) : _scheduler.EnqueueLow(_jobs[i]);
            if (!accepted) throw new InvalidOperationException("Scheduler rejected work");
        }
        if (!_completed.Task.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Job batch did not finish");
        _batches++;
    }

    private void Validate()
    {
        if (_scheduler.Failures.Count != 0 || _jobs.Any(j => j.Executions != _batches))
            throw new InvalidOperationException("Scheduler did not execute every job exactly once per batch");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        if (!_scheduler.Stop()) throw new TimeoutException("Scheduler did not stop");
        try { Validate(); }
        finally { _provider.Dispose(); _environment.Dispose(); }
    }
}
