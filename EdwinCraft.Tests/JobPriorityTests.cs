using System.Collections.Concurrent;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public class JobPriorityTests
{
    private sealed class Job(Action execute, Action? discard = null) : IJob
    {
        public void Execute(JobContext context) => execute();
        public void Discard(JobContext? context) => discard?.Invoke();
    }

    private static void Start(EngineSession session, int workers = 1) =>
        session.JobScheduler.Start(workers, new JobContext(session.TerrainGenerator, session.ChunkProvider, session.BlockRegistry));

    [Fact]
    public async Task FourQueuesRespectPriorityAndFifoWithinEachQueue()
    {
        using var session = new EngineSession(new GameSettings());
        var order = new ConcurrentQueue<string>();
        foreach (var priority in Enum.GetValues<JobPriority>().Reverse())
            for (int i = 0; i < 2; i++)
            {
                string name = $"{priority}-{i}";
                Assert.True(session.JobScheduler.Enqueue(new Job(() => order.Enqueue(name)), priority));
            }
        Assert.Equal(new(2,2,2,2), session.JobScheduler.PriorityQueueDepths);
        Start(session);
        Assert.True(await TestHelpers.WaitUntil(() => order.Count == 8));
        Assert.Equal(new[] { "NextFrame-0", "NextFrame-1", "Interactive-0", "Interactive-1",
            "Streaming-0", "Streaming-1", "Background-0", "Background-1" }, order.ToArray());
        Assert.Equal(0, session.JobScheduler.PriorityQueueDepths.Total);
    }

    [Fact]
    public async Task BackgroundAndStreamingProgressWhileInteractiveQueueRemainsBusy()
    {
        using var session = new EngineSession(new GameSettings());
        var order = new ConcurrentQueue<JobPriority>();
        foreach (var priority in new[] { JobPriority.Interactive, JobPriority.Streaming, JobPriority.Background })
            for (int i = 0; i < 40; i++)
                session.JobScheduler.Enqueue(new Job(() => order.Enqueue(priority)), priority);
        Start(session);
        Assert.True(await TestHelpers.WaitUntil(() => order.Count == 120));
        var firstCycle = order.Take(15).ToArray();
        Assert.Equal(8, firstCycle.Count(p => p == JobPriority.Interactive));
        Assert.Equal(4, firstCycle.Count(p => p == JobPriority.Streaming));
        Assert.All(firstCycle[12..], p => Assert.Equal(JobPriority.Background, p));
    }

    [Fact]
    public async Task NextFrameOvertakesWaitingJobsButDoesNotInterruptRunningWork()
    {
        using var session = new EngineSession(new GameSettings());
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var order = new ConcurrentQueue<string>();
        session.JobScheduler.Enqueue(new Job(() => { entered.Set(); release.Wait(); order.Enqueue("running"); }), JobPriority.Background);
        Start(session);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            session.JobScheduler.Enqueue(new Job(() => order.Enqueue("interactive")), JobPriority.Interactive);
            session.JobScheduler.Enqueue(new Job(() => order.Enqueue("urgent")), JobPriority.NextFrame);
            Assert.Empty(order);
        }
        finally { release.Set(); }
        Assert.True(await TestHelpers.WaitUntil(() => order.Count == 3));
        Assert.Equal(new[] { "running", "urgent", "interactive" }, order.ToArray());
    }

    [Fact]
    public void StopDiscardsEveryQueueOnceAndRejectsAllPriorities()
    {
        using var session = new EngineSession(new GameSettings());
        int ran = 0, discarded = 0;
        foreach (var priority in Enum.GetValues<JobPriority>())
            session.JobScheduler.Enqueue(new Job(() => ran++, () => discarded++), priority);
        Assert.Equal(4, session.JobScheduler.PriorityQueueDepths.Total);
        Assert.True(session.JobScheduler.Stop());
        Assert.True(session.JobScheduler.Stop());
        Assert.Equal(0, ran);
        Assert.Equal(4, discarded);
        Assert.Equal(0, session.JobScheduler.PriorityQueueDepths.Total);
        foreach (var priority in Enum.GetValues<JobPriority>())
            Assert.False(session.JobScheduler.Enqueue(new Job(() => ran++), priority));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.JobScheduler.Enqueue(new Job(() => ran++), (JobPriority)(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.JobScheduler.Enqueue(new Job(() => ran++), (JobPriority)4));
    }

    [Fact]
    public async Task ConcurrentProducersAndWorkersExecuteEachPriorityJobOnce()
    {
        using var session = new EngineSession(new GameSettings());
        int[] executions = new int[400];
        Start(session, 4);
        Parallel.For(0, executions.Length, i =>
            Assert.True(session.JobScheduler.Enqueue(new Job(() => Interlocked.Increment(ref executions[i])), (JobPriority)(i % 4))));
        Assert.True(await TestHelpers.WaitUntil(() => executions.Sum() == executions.Length));
        Assert.True(session.JobScheduler.Stop());
        Assert.All(executions, count => Assert.Equal(1, count));
        Assert.Equal(0, session.JobScheduler.PriorityQueueDepths.Total);
    }
}
