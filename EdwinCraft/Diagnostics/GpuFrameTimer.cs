using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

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
internal sealed unsafe class TimerQueries : IGpuTimerQueries
{
    private const int Most = 64;
    private readonly Gpu _gpu;
    private readonly QueryPool _pool;
    private readonly double _nanosecondsPerTick;
    private readonly ulong _mask;
    private readonly long[] _frames = new long[Most];
    private uint _created, _deleted, _active;

    public bool Supported { get; }

    public TimerQueries(Gpu gpu)
    {
        _gpu = gpu;
        var device = gpu.Device;
        uint count = device.QueueFamily + 1;
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* data = families) device.Vk.GetPhysicalDeviceQueueFamilyProperties(device.PhysicalDevice, &count, data);
        int bits = (int)families[device.QueueFamily].TimestampValidBits;
        if (bits == 0) return;
        _mask = ulong.MaxValue >> (64 - bits);
        _nanosecondsPerTick = device.Properties.Limits.TimestampPeriod;
        var info = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = Most * 2 };
        VulkanDevice.Check(device.Vk.CreateQueryPool(device.Device, &info, null, out _pool));
        Supported = true;
    }

    // Numbers start at 1; 0 means none.
    public uint Create() => _created < Most ? ++_created : throw new InvalidOperationException("Too many timers.");

    public void Begin(uint query)
    {
        _active = query;
        var commands = _gpu.BeginCopy();
        _gpu.Device.Vk.CmdResetQueryPool(commands, _pool, First(query), 2);
        Stamp(commands, First(query));
    }

    public void End()
    {
        Stamp(_gpu.Record(), First(_active) + 1);
        _frames[_active - 1] = _gpu.Frame;
    }

    private void Stamp(CommandBuffer commands, uint slot) => _gpu.Device.Vk.CmdWriteTimestamp2(commands, PipelineStageFlags2.AllCommandsBit, _pool, slot);

    // Asking the pool itself would find the times of an earlier use until the card has reached the reset.
    public bool Available(uint query) => _gpu.FinishedFrame >= _frames[query - 1];

    public ulong ReadNanoseconds(uint query)
    {
        ulong* times = stackalloc ulong[2];
        var device = _gpu.Device;
        VulkanDevice.Check(device.Vk.GetQueryPoolResults(device.Device, _pool, First(query), 2, 2 * sizeof(ulong), times, sizeof(ulong), QueryResultFlags.Result64Bit | QueryResultFlags.ResultWaitBit));
        return (ulong)(((times[1] - times[0]) & _mask) * _nanosecondsPerTick);
    }

    public void Delete(uint query)
    {
        if (++_deleted < _created) return;
        _gpu.AfterFrame(() => _gpu.Device.Vk.DestroyQueryPool(_gpu.Device.Device, _pool, null));
    }

    private static uint First(uint query) => (query - 1) * 2;
}
