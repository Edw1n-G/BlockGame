using System.Diagnostics;

namespace EdwinCraft.Core.Jobs;

/// <summary>Runs CPU jobs on session-owned workers. A scheduler is single-use.</summary>
public class JobScheduler
{
    private enum State { Created, Running, Stopping, Stopped }
    private readonly object _gate = new();
    private readonly Queue<IJob>[] _queues = [new(), new(), new(), new()];
    // Non-critical work gets 8:4:3 dispatch opportunities per cycle; empty slots are skipped.
    private static readonly JobPriority[] ServiceOrder =
    [
        JobPriority.Interactive, JobPriority.Interactive, JobPriority.Interactive, JobPriority.Interactive,
        JobPriority.Interactive, JobPriority.Interactive, JobPriority.Interactive, JobPriority.Interactive,
        JobPriority.Streaming, JobPriority.Streaming, JobPriority.Streaming, JobPriority.Streaming,
        JobPriority.Background, JobPriority.Background, JobPriority.Background
    ];
    private int _serviceSlot;
    private readonly List<Thread> _workers = new();
    private State _state;
    private int _generationQueued, _meshQueued;
    private JobContext? _context;
    private readonly Queue<Exception> _failures = new();
    private const int MaxRetainedFailures = 32;

    /// <summary>Failures are retained for diagnostics rather than lost on worker threads.</summary>
    public IReadOnlyCollection<Exception> Failures { get { lock (_gate) return _failures.ToArray(); } }

    private void ReportFailure(Exception ex)
    {
        lock (_gate)
        {
            if (_failures.Count == MaxRetainedFailures) _failures.Dequeue();
            _failures.Enqueue(ex);
        }
        Console.Error.WriteLine($"[JobScheduler] {ex}");
    }

    public void Start(int workerCount, JobContext jobcontext)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workerCount);
        ArgumentNullException.ThrowIfNull(jobcontext);
        lock (_gate)
        {
            if (_state != State.Created) throw new InvalidOperationException("Scheduler has already started or stopped.");
            _context = jobcontext;
            _state = State.Running;
            for (int i = 0; i < workerCount; i++)
            {
                var worker = new Thread(WorkerLoop)
                {
                    IsBackground = true, Name = $"Chunk worker {i}",
                    // With a worker on nearly every core, drawing still goes first.
                    Priority = ThreadPriority.BelowNormal
                };
                _workers.Add(worker);
                worker.Start();
            }
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Waiting jobs only; updated under the scheduler gate without scanning the queue.</summary>
    public (int Generation, int Mesh) QueueDepths
    {
        get { lock (_gate) return (_generationQueued, _meshQueued); }
    }

    public JobQueueDepths PriorityQueueDepths
    {
        get { lock (_gate) return new(_queues[0].Count, _queues[1].Count, _queues[2].Count, _queues[3].Count); }
    }

    private void CountQueued(IJob job, int delta)
    {
        if (job is ChunkLoadOrGenerateJob) _generationQueued += delta;
        else if (job is MeshGenerateJob) _meshQueued += delta;
    }

    /// <summary>Returns false after shutdown begins; the caller then owns discarding the rejected job.</summary>
    public bool Enqueue(IJob job, JobPriority priority)
    {
        ArgumentNullException.ThrowIfNull(job);
        if ((uint)priority >= (uint)_queues.Length) throw new ArgumentOutOfRangeException(nameof(priority));
        lock (_gate)
        {
            if (_state is State.Stopping or State.Stopped) return false;
            _queues[(int)priority].Enqueue(job);
            CountQueued(job, 1);
            Monitor.Pulse(_gate);
            return true;
        }
    }

    // Called under _gate. FIFO order is preserved within every queue, across all workers.
    private bool TryTake(out IJob job)
    {
        if (_queues[(int)JobPriority.NextFrame].TryDequeue(out job!)) return true;
        for (int checkedSlots = 0; checkedSlots < ServiceOrder.Length; checkedSlots++)
        {
            JobPriority priority = ServiceOrder[_serviceSlot];
            _serviceSlot = (_serviceSlot + 1) % ServiceOrder.Length;
            if (_queues[(int)priority].TryDequeue(out job!)) return true;
        }
        job = null!;
        return false;
    }

    private void WorkerLoop()
    {
        while (true)
        {
            IJob job = null!;
            lock (_gate)
            {
                while (_state == State.Running && !TryTake(out job)) Monitor.Wait(_gate);
                if (_state != State.Running) return;
                CountQueued(job, -1);
            }
            try { job.Execute(_context!); }
            catch (Exception ex)
            {
                ReportFailure(ex);
            }
        }
    }

    /// <summary>Discards waiting work, then waits up to one deadline for in-flight jobs.</summary>
    public bool Stop(TimeSpan? timeout = null)
    {
        TimeSpan limit = timeout ?? TimeSpan.FromSeconds(10);
        if (limit < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
        var clock = Stopwatch.StartNew();
        lock (_gate)
        {
            if (_state == State.Stopped) return true;
            if (_state != State.Stopping)
            {
                _state = State.Stopping;
                // Cancellation is bookkeeping only; no GPU operations are allowed here.
                foreach (var queue in _queues)
                {
                    while (queue.TryDequeue(out var job))
                        try { job.Discard(_context); }
                        catch (Exception ex) { ReportFailure(ex); }
                }
                _generationQueued = _meshQueued = 0;
                Monitor.PulseAll(_gate);
            }
        }
        foreach (Thread worker in _workers)
        {
            TimeSpan remaining = limit - clock.Elapsed;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            if (worker == Thread.CurrentThread || !worker.Join(remaining))
            {
                if (limit > TimeSpan.Zero)
                    Console.Error.WriteLine("[JobScheduler] Timed out waiting for workers; resources remain alive.");
                return false;
            }
        }
        lock (_gate) _state = State.Stopped;
        return true;
    }
}
