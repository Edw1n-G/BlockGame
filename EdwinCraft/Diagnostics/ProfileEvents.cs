using System.Diagnostics.Tracing;

namespace EdwinCraft.Diagnostics;

/// <summary>
/// What the game tells a profiler that has attached itself from outside (<c>tools/FlameGraphs</c>). Nothing is measured
/// or sent while nobody listens. The names and numbers here are read by that tool: change both together.
/// </summary>
[EventSource(Name = SourceName)]
internal sealed class ProfileEvents : EventSource
{
    public const string SourceName = "EdwinCraft-Profile";

    public static class Keywords
    {
        /// <summary>Times of the graphics card for each frame.</summary>
        public const EventKeywords Gpu = (EventKeywords)1;
        /// <summary>Who holds graphics memory, once per second.</summary>
        public const EventKeywords Memory = (EventKeywords)2;
    }

    /// <summary>A part of a finished frame. Its time includes the parts inside it.</summary>
    /// <param name="path">Names from the whole frame down to this part, separated by '/'.</param>
    [Event(1, Keywords = Keywords.Gpu)]
    public void GpuPart(string path, long nanoseconds) => WriteEvent(1, path, nanoseconds);

    /// <summary>Comes after the parts of a frame.</summary>
    [Event(2, Keywords = Keywords.Gpu)]
    public void GpuFrame(long frame) => WriteEvent(2, frame);

    /// <summary>Graphics memory in use; paths do not include each other.</summary>
    [Event(3, Keywords = Keywords.Memory)]
    public void GpuMemory(string path, long bytes, int count) => WriteEvent(3, path, bytes, count);

    /// <summary>Comes after the memory of one moment.</summary>
    /// <param name="ownMemory">Whether the card has memory of its own, so that this is not part of the process's memory.</param>
    /// <param name="processBytes">What the process takes on the card by the driver's count; 0 when it does not say.</param>
    [Event(4, Keywords = Keywords.Memory)]
    public void GpuMemoryDone(string card, bool ownMemory, long processBytes) => WriteEvent(4, card, ownMemory, processBytes);

    /// <summary>The computer's memory at the same moment.</summary>
    /// <param name="workingSet">Everything of the process that is in memory.</param>
    /// <param name="managedBytes">What the garbage collector has taken for objects, free space included.</param>
    [Event(5, Keywords = Keywords.Memory)]
    public void ProcessMemory(long workingSet, long managedBytes) => WriteEvent(5, workingSet, managedBytes);
}
