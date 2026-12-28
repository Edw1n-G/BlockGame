using System.Text.RegularExpressions;

namespace EdwinCraft.FlameGraphs;

/// <summary>Turns methods as the runtime names them into boxes, and tells waiting from working.</summary>
internal static partial class CallStacks
{
    /// <summary>Methods in which a thread only waits. One of them at the end of a stack means that it did no work.</summary>
    private static readonly string[] Waits =
    [
        "WaitHandle.", "Monitor.Wait", "Monitor.ObjWait", "Monitor.Enter", "Thread.Sleep", "Thread.Join", "Thread.Yield", "Thread.SpinWait", "LowLevelLifoSemaphore.", "LowLevelLock.", "LowLevelMonitor.",
        "SpinWait.", "Condition.Wait", "Lock.TryEnterSlow", "WaitSubsystem", "FramePacer.", "WaitForFences", "Gpu.WaitFor", "Swapchain.Acquire", "Swapchain.Present", "AcquireNextImage", "QueuePresent",
        "WaitForSocketEvents", "WaitForSignal", "Interop.Kernel32.WaitFor", "GetQueuedCompletionStatus", "SocketAsyncEngine.", "PosixSignalRegistration", "FinalizerThread"
    ];

    /// <summary>Outermost first, full names.</summary>
    /// <param name="native">Whether the thread was in native code, called by the innermost method.</param>
    public static bool IsWaiting(IReadOnlyList<string> stack, bool native)
    {
        // The runtime does not name the call with which these loops wait for work, and they call nothing else that is native.
        if (native && (stack[^1].Contains("JobScheduler.WorkerLoop") || stack[^1].Contains("VisibleChunkLoader.Update"))) return true;
        // The innermost frames may be a helper of the call that waits.
        for (int i = stack.Count - 1; i >= Math.Max(0, stack.Count - 4); i--)
            if (Waits.Any(stack[i].Contains)) return true;
        return false;
    }

    public static Kind KindOf(string method) =>
        method.StartsWith("EdwinCraft.", StringComparison.Ordinal) || method.StartsWith("Program", StringComparison.Ordinal) ? Kind.Game
        : method.StartsWith("Silk.NET.", StringComparison.Ordinal) || method.StartsWith("Egui", StringComparison.Ordinal) ? Kind.Graphics
        : Kind.Runtime;

    /// <summary>"EdwinCraft.Graphics.Renderer.Render(int32)" becomes "Renderer.Render".</summary>
    public static string Short(string method)
    {
        int arguments = method.IndexOf('(');
        string name = arguments > 0 ? method[..arguments] : method;
        // Compilers' names for lambdas, local functions and iterators: "Foo+<>c.<Bar>b__3_0", "Foo.<Bar>g__Step|7_1".
        name = LocalFunction().Replace(name, "$1 ($2)");
        name = Lambda().Replace(name, "$1 (Lambda)");
        name = Closure().Replace(name, "");
        name = Generic().Replace(name, "");
        name = StateMachine().Replace(name, "$1");
        // Keep the class, nested or not, and the method.
        string[] parts = name.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (name.EndsWith("..ctor", StringComparison.Ordinal) || name.EndsWith("..cctor", StringComparison.Ordinal))
            return parts.Length >= 2 ? $"new {parts[^2].Replace('+', '.')}" : name;
        string result = parts.Length >= 2 ? $"{parts[^2]}.{parts[^1]}" : name;
        return result.Replace('+', '.');
    }

    [GeneratedRegex(@"<([^<>]*)>g__(\w+)\|[\d_]+")] private static partial Regex LocalFunction();
    [GeneratedRegex(@"<([^<>]*)>b__[\d_]+")] private static partial Regex Lambda();
    [GeneratedRegex(@"\+<>c(__DisplayClass[\d_]+)?")] private static partial Regex Closure();
    [GeneratedRegex(@"`\d+(\[[^\]]*\])*|\[[^\]]*\]")] private static partial Regex Generic();
    [GeneratedRegex(@"<(\w+)>d__\d+")] private static partial Regex StateMachine();
}
