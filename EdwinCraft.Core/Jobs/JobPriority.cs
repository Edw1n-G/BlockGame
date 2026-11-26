namespace EdwinCraft.Core.Jobs;

/// <summary>CPU scheduling intent, not a deadline. Running jobs are never preempted.</summary>
public enum JobPriority
{
    /// <summary>Short frame-critical CPU work; selected before any other waiting work.</summary>
    NextFrame = 0,
    /// <summary>Prompt visible feedback, including bounded chunk meshing.</summary>
    Interactive = 1,
    /// <summary>World streaming, including chunk generation; some delay is acceptable.</summary>
    Streaming = 2,
    /// <summary>Maintenance or speculative work that can tolerate multiple seconds of delay.</summary>
    Background = 3
}

/// <summary>Waiting jobs in each priority queue, excluding executing jobs and GPU uploads.</summary>
public readonly record struct JobQueueDepths(int NextFrame, int Interactive, int Streaming, int Background)
{
    public int Total => NextFrame + Interactive + Streaming + Background;
}
