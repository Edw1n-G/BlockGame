using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>Places in the frame at which the card notes the time. The time of a stamp is when everything recorded before it is done.</summary>
internal interface ITimeStamps : IDisposable
{
    /// <summary>False on a card that has no clock; nothing else may be called then.</summary>
    bool Supported { get; }
    /// <summary>Starts the frame if nothing has been recorded yet; every stamp of earlier frames is finished then.</summary>
    void BeginFrame();
    /// <summary>Frees slots for new stamps. Ends drawing, so do it before the first draw.</summary>
    void Reset(uint first, uint count);
    void Stamp(uint slot);
    bool Finished(uint slot);
    /// <summary>Time from the finished stamp in <paramref name="slot"/> to the one in the next slot.</summary>
    ulong Nanoseconds(uint slot);
}

internal sealed unsafe class TimeStamps : ITimeStamps
{
    private readonly Gpu _gpu;
    private readonly QueryPool _pool;
    private readonly double _nanosecondsPerTick;
    private readonly ulong _mask;
    private readonly long[] _frames;

    public bool Supported { get; }

    public TimeStamps(Gpu gpu, uint slots)
    {
        _gpu = gpu;
        _frames = new long[slots];
        var device = gpu.Device;
        uint count = device.QueueFamily + 1;
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* data = families) device.Vk.GetPhysicalDeviceQueueFamilyProperties(device.PhysicalDevice, &count, data);
        int bits = (int)families[device.QueueFamily].TimestampValidBits;
        if (bits == 0) return;
        _mask = ulong.MaxValue >> (64 - bits);
        _nanosecondsPerTick = device.Properties.Limits.TimestampPeriod;
        var info = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = slots };
        VulkanDevice.Check(device.Vk.CreateQueryPool(device.Device, &info, null, out _pool));
        Supported = true;
    }

    public void BeginFrame() => _gpu.Record();

    public void Reset(uint first, uint count) => _gpu.Device.Vk.CmdResetQueryPool(_gpu.BeginCopy(), _pool, first, count);

    public void Stamp(uint slot)
    {
        _gpu.Device.Vk.CmdWriteTimestamp2(_gpu.Record(), PipelineStageFlags2.AllCommandsBit, _pool, slot);
        _frames[slot] = _gpu.Frame;
    }

    // Asking the pool itself would find the times of an earlier use until the card has reached the reset.
    public bool Finished(uint slot) => _gpu.FinishedFrame >= _frames[slot];

    public ulong Nanoseconds(uint slot)
    {
        ulong* times = stackalloc ulong[2];
        var device = _gpu.Device;
        VulkanDevice.Check(device.Vk.GetQueryPoolResults(device.Device, _pool, slot, 2, 2 * sizeof(ulong), times, sizeof(ulong), QueryResultFlags.Result64Bit | QueryResultFlags.ResultWaitBit));
        return (ulong)(((times[1] - times[0]) & _mask) * _nanosecondsPerTick);
    }

    public void Dispose()
    {
        if (Supported) _gpu.AfterFrame(() => _gpu.Device.Vk.DestroyQueryPool(_gpu.Device.Device, _pool, null));
    }
}
