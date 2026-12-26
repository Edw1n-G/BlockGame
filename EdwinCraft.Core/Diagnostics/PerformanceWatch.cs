namespace EdwinCraft.Core.Diagnostics;

/// <summary>
/// Collects a sample per second and has it judged every <see cref="SamplesPerReport"/> seconds of play. Counts only
/// what is typical: not the loading after a start or a changed setting, and nothing around a pause.
/// </summary>
public sealed class PerformanceWatch(PerformanceAdvisor advisor)
{
    public const int SamplesPerReport = 10;
    /// <summary>Longest wait for terrain to be loaded; who flies on and on never sees the end of it.</summary>
    public const int LongestLoading = 60;
    /// <summary>Samples after a break that still hold a part of it.</summary>
    public const int SkippedAfterBreak = 2;

    private readonly List<PerformanceSample> _samples = [];
    private PerformanceSetup? _setup;
    private int _skip, _loading;

    /// <summary>The last judgement; null until there is one for the present settings.</summary>
    public PerformanceReport? Report { get; private set; }

    /// <summary>A pause, or a window nobody sees: what is measured now says nothing.</summary>
    public void Interrupt() => _skip = SkippedAfterBreak;

    /// <summary>Forgets everything.</summary>
    public void Reset()
    {
        _setup = null;
        Report = null;
        _samples.Clear();
    }

    /// <param name="loaded">Whether all terrain in sight is there.</param>
    public void Add(in PerformanceSample sample, PerformanceSetup setup, bool loaded)
    {
        if (setup != _setup)
        {
            Reset();
            _setup = setup;
            _loading = LongestLoading;
            Interrupt();
        }
        if (_skip > 0)
        {
            _skip--;
            return;
        }
        if (loaded) _loading = 0;
        else if (_loading > 0)
        {
            _loading--;
            return;
        }
        if (sample.FrameMs <= 0) return;
        _samples.Add(sample);
        if (_samples.Count < SamplesPerReport) return;
        Report = advisor.Judge(Typical(), setup);
        _samples.Clear();
    }

    /// <summary>The middle of all samples, so that one bad second does not count.</summary>
    private PerformanceSample Typical() => new(Middle(s => s.FrameMs) ?? 0, Middle(s => s.CpuMs) ?? 0, Middle(s => s.GpuMs), Middle(s => s.GrassMs), Middle(s => s.OthersLoad));

    private double? Middle(Func<PerformanceSample, double?> value)
    {
        var known = _samples.Select(value).OfType<double>().Order().ToList();
        return known.Count == 0 ? null : known[known.Count / 2];
    }
}
