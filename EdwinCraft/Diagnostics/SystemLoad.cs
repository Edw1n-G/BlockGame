using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EdwinCraft.Diagnostics;

/// <summary>How busy other programs keep the processor, on Windows and Linux.</summary>
/// <param name="read">Time all cores together have worked since the computer started, and time this program has; null when unknown.</param>
internal sealed class SystemLoad(Func<(TimeSpan All, TimeSpan Own)?> read, Func<TimeSpan> now, int cores)
{
    private (TimeSpan All, TimeSpan Own, TimeSpan At)? _before;

    public SystemLoad() : this(ReadSystem, () => Stopwatch.GetElapsedTime(0), Environment.ProcessorCount) { }

    /// <summary>The part of all cores other programs used since the last call, 0 to 1; null at first and where it is unknown.</summary>
    public double? Others()
    {
        var before = _before;
        var at = now();
        if (read() is not { } times)
        {
            _before = null;
            return null;
        }
        _before = (times.All, times.Own, at);
        if (before is not { } last || at <= last.At) return null;
        var others = times.All - last.All - (times.Own - last.Own);
        return Math.Clamp(others / ((at - last.At) * cores), 0, 1);
    }

    private static (TimeSpan, TimeSpan)? ReadSystem()
    {
        if (OperatingSystem.IsWindows())
            // Kernel time has the idle time in it.
            return GetSystemTimes(out long idle, out long kernel, out long user) ? (TimeSpan.FromTicks(kernel + user - idle), Environment.CpuUsage.TotalTime) : null;
        if (!OperatingSystem.IsLinux()) return null;
        try { return ParseProcStat(File.ReadLines("/proc/stat").First()) is { } all ? (all, Environment.CpuUsage.TotalTime) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    /// <summary>Working time from the first line of /proc/stat, "cpu user nice system idle iowait irq softirq steal ...", in hundredths of a second. Waiting and what a host took away (steal) do not count.</summary>
    internal static TimeSpan? ParseProcStat(string line)
    {
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 8 || fields[0] != "cpu") return null;
        long sum = 0;
        foreach (int i in (ReadOnlySpan<int>)[1, 2, 3, 6, 7])
        {
            if (!long.TryParse(fields[i], out long value)) return null;
            sum += value;
        }
        return TimeSpan.FromMilliseconds(sum * 10);
    }

    // Times in units of 100 ns, like TimeSpan's.
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
