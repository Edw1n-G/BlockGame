using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Diagnostics;

/// <summary>
/// Measures nested parts of a frame on the graphics card for a flame graph. Unlike <see cref="GpuPartTimer"/>, which
/// always knows the few parts of the debug overlay, parts are made up where they are measured and may contain others.
/// Main thread only.
/// </summary>
/// <param name="stamps">Makes at least <see cref="Slots"/> stamps; called when first needed.</param>
/// <param name="report">Told each part of a finished frame: its path and nanoseconds. Parts come before those that contain them.</param>
/// <param name="frameDone">Told after the parts of a frame.</param>
internal sealed class GpuScopes(Func<ITimeStamps> stamps, Action<string, long> report, Action frameDone) : IDisposable
{
    /// <summary>Parts per frame; more are not measured.</summary>
    internal const int Most = 128;
    public const uint Slots = Most * 2 * Gpu.FramesInFlight;
    private readonly List<(uint Slot, string Path)>[] _finished = [.. Enumerable.Range(0, Gpu.FramesInFlight).Select(_ => new List<(uint, string)>())];
    private readonly Stack<(uint? Slot, string Path)> _open = new();
    // Paths are put together only once.
    private readonly Dictionary<(string Parent, string Name), string> _paths = [];
    private ITimeStamps? _stamps;
    private uint _frame, _used;
    private bool _measuring;

    /// <summary>Starts a frame and its outermost part, before anything is drawn.</summary>
    public void BeginFrame(string name, bool wanted)
    {
        _measuring = false;
        if (!wanted && _stamps == null) return;
        _stamps ??= stamps();
        if (!_stamps.Supported) return;
        _frame = (_frame + 1) % Gpu.FramesInFlight;
        _stamps.BeginFrame();
        var finished = _finished[_frame];
        foreach (var (slot, path) in finished) report(path, (long)_stamps.Nanoseconds(slot));
        if (finished.Count > 0) frameDone();
        finished.Clear();
        if (!wanted) return;
        _measuring = true;
        _used = 0;
        _stamps.Reset(_frame * Most * 2, Most * 2);
        Begin(name);
    }

    public Part Begin(string name)
    {
        if (!_measuring) return default;
        string path = name;
        if (_open.TryPeek(out var parent) && !_paths.TryGetValue((parent.Path, name), out path!))
            _paths[(parent.Path, name)] = path = $"{parent.Path}/{name}";
        uint? slot = null;
        if (_used < Most)
        {
            slot = (_frame * Most + _used++) * 2;
            _stamps!.Stamp(slot.Value);
        }
        _open.Push((slot, path));
        return new(this);
    }

    /// <summary>Ends the outermost part and any an exception left open.</summary>
    public void EndFrame()
    {
        while (_open.Count > 0) End();
        _measuring = false;
    }

    private void End()
    {
        if (!_open.TryPop(out var part) || part.Slot is not { } slot) return;
        _stamps!.Stamp(slot + 1);
        _finished[_frame].Add((slot, part.Path));
    }

    public void Dispose() => _stamps?.Dispose();

    /// <summary>Ends a part when disposed; does nothing while nobody measures.</summary>
    public readonly struct Part(GpuScopes owner) : IDisposable
    {
        public void Dispose() => owner?.End();
    }
}
