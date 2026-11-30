namespace EdwinCraft.Core.Jobs;

/// <summary>A unit of background work executed by the job scheduler.</summary>
public interface IJob
{
    void Execute(JobContext context);

    /// <summary>Releases bookkeeping for a job discarded before execution.</summary>
    void Discard(JobContext? context) { }
}
