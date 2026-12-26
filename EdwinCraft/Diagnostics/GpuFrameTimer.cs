using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Diagnostics;

internal interface IGpuTimerQueries
{
    bool Supported { get; }
    uint Create();
    void Begin(uint query);
    void End();
    bool Available(uint query);
    ulong ReadNanoseconds(uint query);
    void Delete(uint query);
}

/// <summary>Bounded asynchronous queries, owned and polled exclusively by the main thread.</summary>
internal sealed class GpuFrameTimer : IDisposable
{
    public const string Method = EdwinCraft.Core.Diagnostics.FrameBenchmarkSummary.CurrentGpuTimingMethod;
    private readonly IGpuTimerQueries _queries;
    private readonly uint[] _ids;
    private readonly int[] _frames;
    private int _head, _tail;
    private bool _active, _disposed;
    public bool Supported => _queries.Supported;
    public int Pending { get; private set; }
    public int Dropped { get; private set; }

    public GpuFrameTimer(IGpuTimerQueries queries, int capacity = 32)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _queries = queries;
        _ids = new uint[capacity];
        _frames = new int[capacity];
        if (!Supported) return;
        try { for (int i = 0; i < capacity; i++) _ids[i] = queries.Create(); }
        catch { Dispose(); throw; }
    }

    public void Begin(int frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_active) throw new InvalidOperationException("GPU timer already active");
        if (!Supported) return;
        // Never wait or overwrite a pending result; missing samples disqualify GPU comparison.
        if (Pending == _ids.Length) { Dropped++; return; }
        _queries.Begin(_ids[_tail]);
        _frames[_tail] = frame;
        _active = true;
    }

    public void End()
    {
        if (!_active) return;
        _queries.End();
        _active = false;
        _tail = (_tail + 1) % _ids.Length;
        Pending++;
    }

    public void Poll(Action<int, double> record)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (Pending > 0 && _queries.Available(_ids[_head]))
        {
            ulong nanoseconds = _queries.ReadNanoseconds(_ids[_head]);
            record(_frames[_head], nanoseconds / 1_000_000d);
            _head = (_head + 1) % _ids.Length;
            Pending--;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        End();
        foreach (uint id in _ids) if (id != 0) _queries.Delete(id);
        _disposed = true;
    }
}

/// <summary>Two time stamps per query: one before and one after what is measured.</summary>
internal sealed class TimerQueries(Gpu gpu) : IGpuTimerQueries
{
    private const int Most = 64;
    private readonly TimeStamps _stamps = new(gpu, Most * 2);
    private uint _created, _deleted, _active;

    public bool Supported => _stamps.Supported;

    // Numbers start at 1; 0 means none.
    public uint Create() => _created < Most ? ++_created : throw new InvalidOperationException("Too many timers.");

    public void Begin(uint query)
    {
        _active = query;
        _stamps.Reset(First(query), 2);
        _stamps.Stamp(First(query));
    }

    public void End() => _stamps.Stamp(First(_active) + 1);
    public bool Available(uint query) => _stamps.Finished(First(query) + 1);
    public ulong ReadNanoseconds(uint query) => _stamps.Nanoseconds(First(query));

    public void Delete(uint query)
    {
        if (++_deleted >= _created) _stamps.Dispose();
    }

    private static uint First(uint query) => (query - 1) * 2;
}
