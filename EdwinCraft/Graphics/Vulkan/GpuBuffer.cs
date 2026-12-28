using System.Runtime.CompilerServices;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>
/// Part of a buffer, as shaders and draws take it. A slice from <see cref="Gpu.Upload{T}"/> lives only until the frame
/// is submitted; <see cref="Frame"/> says which one, and 0 stands for a buffer that stays.
/// </summary>
public readonly record struct BufferSlice(Buffer Buffer, ulong Offset, ulong Size, long Frame = 0)
{
    public BufferSlice From(ulong offset) => this with { Offset = Offset + offset, Size = Size - offset };
}

/// <summary>
/// A buffer on the graphics card that can be used for everything (storage, vertices, indices, commands). Writing goes
/// through the frame's command buffer, so it is ordered with the draws around it. Main thread only.
/// </summary>
public sealed unsafe class GpuBuffer : IDisposable
{
    private const BufferUsageFlags AllUsages = BufferUsageFlags.StorageBufferBit | BufferUsageFlags.UniformBufferBit |
        BufferUsageFlags.VertexBufferBit | BufferUsageFlags.IndexBufferBit | BufferUsageFlags.IndirectBufferBit |
        BufferUsageFlags.TransferSrcBit | BufferUsageFlags.TransferDstBit;
    private const BufferUsageFlags RayUsages = BufferUsageFlags.ShaderDeviceAddressBit | BufferUsageFlags.AccelerationStructureStorageBitKhr |
        BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr;

    private readonly Gpu _gpu;
    private GpuAllocation _allocation;

    public Buffer Handle { get; private set; }
    public ulong Size { get; }
    /// <summary>The processor's view of the contents; null unless made for reading back or for uploads.</summary>
    internal byte* Pointer => (byte*)_allocation.Pointer;

    private GpuBuffer(Gpu gpu, ulong size, MemoryPropertyFlags required, MemoryPropertyFlags preferred, string madeIn)
    {
        _gpu = gpu;
        Size = size;
        var info = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo, Size = size, Usage = gpu.Device.HasRayQueries ? AllUsages | RayUsages : AllUsages
        };
        var (vk, device) = (gpu.Device.Vk, gpu.Device.Device);
        Buffer handle;
        VulkanDevice.Check(vk.CreateBuffer(device, &info, null, &handle));
        Handle = handle;
        _allocation = gpu.Memory.Allocate(vk.GetBufferMemoryRequirements(device, handle), required, image: false, madeIn, "Buffer", preferred);
        VulkanDevice.Check(vk.BindBufferMemory(device, handle, _allocation.Memory, _allocation.Offset));
    }

    /// <summary>A buffer in the card's own memory. Its contents are undefined until written.</summary>
    /// <param name="madeIn">Filled in by the compiler; names the owner in <see cref="GpuMemory.Uses"/>.</param>
    public GpuBuffer(Gpu gpu, ulong size, [CallerFilePath] string madeIn = "") : this(gpu, size, MemoryPropertyFlags.DeviceLocalBit, 0, madeIn) { }

    /// <summary>A buffer in the card's own memory holding <paramref name="data"/>.</summary>
    public static GpuBuffer From<T>(Gpu gpu, ReadOnlySpan<T> data, [CallerFilePath] string madeIn = "") where T : unmanaged
    {
        var buffer = new GpuBuffer(gpu, (ulong)Math.Max(1, data.Length) * (ulong)sizeof(T), madeIn);
        buffer.Write(data);
        return buffer;
    }

    /// <summary>A buffer the processor fills and the card reads.</summary>
    internal static GpuBuffer ForUploads(Gpu gpu, ulong size, [CallerFilePath] string madeIn = "") =>
        new(gpu, size, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, 0, madeIn);

    /// <summary>A buffer the card fills and the processor reads with <see cref="Read{T}"/>.</summary>
    public static GpuBuffer ForReading(Gpu gpu, ulong size, [CallerFilePath] string madeIn = "") =>
        new(gpu, size, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, MemoryPropertyFlags.HostCachedBit, madeIn);

    public static implicit operator BufferSlice(GpuBuffer buffer) => new(buffer.Handle, 0, buffer.Size);

    public BufferSlice Slice(ulong offset, ulong size) => new(Handle, offset, size);

    /// <summary>Replaces bytes from <paramref name="offset"/> on, in order with the frame's other work.</summary>
    public void Write<T>(ReadOnlySpan<T> data, ulong offset = 0) where T : unmanaged
    {
        if (!data.IsEmpty) _gpu.Copy(_gpu.Upload(data), Slice(offset, (ulong)data.Length * (ulong)sizeof(T)));
    }

    /// <summary>
    /// The contents of a buffer made with <see cref="ForReading"/>. Only what a finished frame wrote is there; see
    /// <see cref="Gpu.FinishedFrame"/>.
    /// </summary>
    public ReadOnlySpan<T> Read<T>(int count, ulong offset = 0) where T : unmanaged
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + (ulong)count * (ulong)sizeof(T), Size);
        return new(Pointer + offset, count);
    }

    public void Dispose()
    {
        if (Handle.Handle == 0) return;
        var (handle, allocation) = (Handle, _allocation);
        Handle = default;
        _gpu.AfterFrame(() =>
        {
            _gpu.Device.Vk.DestroyBuffer(_gpu.Device.Device, handle, null);
            _gpu.Memory.Free(allocation);
        });
    }
}
