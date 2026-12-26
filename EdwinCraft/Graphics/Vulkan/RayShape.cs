using System.Runtime.CompilerServices;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>Indexed triangles a <see cref="RayShape"/> is made of; the buffers are only read while it is built.</summary>
/// <param name="Stride">Bytes from one corner to the next; each starts with its position as three floats.</param>
/// <param name="Solid">Whether every ray that meets a triangle ends there. For others the shader decides at each.</param>
public readonly record struct RayTriangles(BufferSlice Vertices, uint Stride, uint VertexCount, BufferSlice Indices, uint IndexCount, bool Solid = true);

/// <summary>
/// The form of a thing rays can meet (a bottom-level acceleration structure). It is put into a frame's
/// <see cref="RayScene"/> as often as the thing is there. Main thread only.
/// </summary>
public sealed unsafe class RayShape : IDisposable
{
    private readonly Gpu _gpu;
    private readonly string _madeIn;
    private GpuBuffer _storage;
    private AccelerationStructureKHR _handle;

    /// <summary>Changes when the shape is made compact, so it only holds for the frame.</summary>
    internal ulong Address { get; private set; }
    /// <summary>Index in the kept part of <see cref="RayScene"/>; -1 when it is not there.</summary>
    internal int KeptAt { get; set; } = -1;
    internal bool IsDisposed => _handle.Handle == 0;

    private RayShape(Gpu gpu, ulong size, string madeIn)
    {
        (_gpu, _madeIn) = (gpu, madeIn);
        _storage = new(gpu, size, madeIn);
        (_handle, Address) = RayBuild.Create(gpu, _storage, AccelerationStructureTypeKHR.BottomLevelKhr);
    }

    /// <summary>Builds a shape from parts, in order with the frame's other work.</summary>
    public static RayShape Build(Gpu gpu, params ReadOnlySpan<RayTriangles> parts) => BuildAll(gpu, [parts.ToArray()])[0];

    /// <summary>Builds several shapes at once, which the card can do side by side.</summary>
    public static RayShape[] BuildAll(Gpu gpu, IReadOnlyList<RayTriangles[]> shapes, [CallerFilePath] string madeIn = "")
    {
        var built = new RayShape[shapes.Count];
        if (built.Length == 0) return built;
        var geometries = new AccelerationStructureGeometryKHR[shapes.Sum(s => s.Length)];
        var ranges = new AccelerationStructureBuildRangeInfoKHR[geometries.Length];
        var counts = new uint[geometries.Length];
        var builds = new AccelerationStructureBuildGeometryInfoKHR[shapes.Count];
        var scratch = new ulong[shapes.Count];
        var rangeStarts = stackalloc AccelerationStructureBuildRangeInfoKHR*[shapes.Count];
        fixed (AccelerationStructureGeometryKHR* geometry = geometries)
        fixed (AccelerationStructureBuildRangeInfoKHR* range = ranges)
        fixed (uint* count = counts)
        {
            int next = 0;
            ulong scratchBytes = 0;
            for (int i = 0; i < built.Length; i++)
            {
                var parts = shapes[i];
                uint* own = count + next;
                rangeStarts[i] = range + next;
                builds[i] = RayBuild.Info(AccelerationStructureTypeKHR.BottomLevelKhr, geometry + next, (uint)parts.Length);
                for (int p = 0; p < parts.Length; p++, next++)
                {
                    geometry[next] = Describe(gpu, parts[p]);
                    range[next] = new(count[next] = parts[p].IndexCount / 3);
                }
                var sizes = RayBuild.Measure(gpu, builds[i], own);
                built[i] = new(gpu, sizes.AccelerationStructureSize, madeIn);
                builds[i].DstAccelerationStructure = built[i]._handle;
                scratch[i] = scratchBytes;
                scratchBytes += RayBuild.AlignScratch(sizes.BuildScratchSize);
            }
            ulong start = gpu.Rays!.Scratch(scratchBytes);
            for (int i = 0; i < built.Length; i++) builds[i].ScratchData.DeviceAddress = start + scratch[i];
            fixed (AccelerationStructureBuildGeometryInfoKHR* data = builds)
                gpu.Device.AccelerationStructures!.CmdBuildAccelerationStructures(gpu.BeginCopy(), (uint)builds.Length, data, rangeStarts);
        }
        gpu.Rays.CompactLater(built);
        return built;
    }

    /// <summary>
    /// Has the card write down how much memory the shapes really need, which is about half of what a build has to ask for.
    /// </summary>
    internal static void AskSizes(Gpu gpu, ReadOnlySpan<RayShape> shapes, QueryPool pool)
    {
        var handles = stackalloc AccelerationStructureKHR[shapes.Length];
        for (int i = 0; i < shapes.Length; i++) handles[i] = shapes[i]._handle;
        var commands = gpu.BeginCopy();
        gpu.Device.Vk.CmdResetQueryPool(commands, pool, 0, (uint)shapes.Length);
        gpu.Device.AccelerationStructures!.CmdWriteAccelerationStructuresProperties(commands, (uint)shapes.Length, handles,
            QueryType.AccelerationStructureCompactedSizeKhr, pool, 0);
    }

    /// <summary>Moves the shape to memory of its real size.</summary>
    internal void Compact(ulong size)
    {
        var storage = new GpuBuffer(_gpu, size, _madeIn);
        var (handle, address) = RayBuild.Create(_gpu, storage, AccelerationStructureTypeKHR.BottomLevelKhr);
        var info = new CopyAccelerationStructureInfoKHR
        {
            SType = StructureType.CopyAccelerationStructureInfoKhr, Src = _handle, Dst = handle, Mode = CopyAccelerationStructureModeKHR.CompactKhr
        };
        _gpu.Device.AccelerationStructures!.CmdCopyAccelerationStructure(_gpu.BeginCopy(), &info);
        Release();
        (_storage, _handle, Address) = (storage, handle, address);
    }

    private static AccelerationStructureGeometryKHR Describe(Gpu gpu, in RayTriangles part)
    {
        gpu.CheckAge(part.Vertices);
        gpu.CheckAge(part.Indices);
        var geometry = new AccelerationStructureGeometryKHR
        {
            SType = StructureType.AccelerationStructureGeometryKhr, GeometryType = GeometryTypeKHR.TrianglesKhr,
            Flags = part.Solid ? GeometryFlagsKHR.OpaqueBitKhr : 0
        };
        geometry.Geometry.Triangles = new()
        {
            SType = StructureType.AccelerationStructureGeometryTrianglesDataKhr, VertexFormat = Format.R32G32B32Sfloat, VertexStride = part.Stride,
            MaxVertex = part.VertexCount - 1, IndexType = IndexType.Uint32,
            VertexData = new() { DeviceAddress = RayBuild.AddressOf(gpu, part.Vertices) }, IndexData = new() { DeviceAddress = RayBuild.AddressOf(gpu, part.Indices) }
        };
        return geometry;
    }

    public void Dispose()
    {
        if (_handle.Handle == 0) return;
        _gpu.Rays?.Drop(this);
        Release();
    }

    private void Release()
    {
        RayBuild.DisposeLater(_gpu, _handle);
        _handle = default;
        _storage.Dispose();
    }
}

/// <summary>What building shapes and scenes has in common.</summary>
internal static unsafe class RayBuild
{
    /// <summary>No card asks for more between the working memory of two builds.</summary>
    internal static ulong AlignScratch(ulong size) => (size + 255) & ~255ul;

    internal static ulong AddressOf(Gpu gpu, BufferSlice slice)
    {
        var info = new BufferDeviceAddressInfo { SType = StructureType.BufferDeviceAddressInfo, Buffer = slice.Buffer };
        return gpu.Device.Vk.GetBufferDeviceAddress(gpu.Device.Device, &info) + slice.Offset;
    }

    internal static (AccelerationStructureKHR, ulong Address) Create(Gpu gpu, GpuBuffer storage, AccelerationStructureTypeKHR type)
    {
        var (api, device) = (gpu.Device.AccelerationStructures!, gpu.Device.Device);
        var info = new AccelerationStructureCreateInfoKHR { SType = StructureType.AccelerationStructureCreateInfoKhr, Buffer = storage.Handle, Size = storage.Size, Type = type };
        AccelerationStructureKHR handle;
        VulkanDevice.Check(api.CreateAccelerationStructure(device, &info, null, &handle));
        var address = new AccelerationStructureDeviceAddressInfoKHR { SType = StructureType.AccelerationStructureDeviceAddressInfoKhr, AccelerationStructure = handle };
        return (handle, api.GetAccelerationStructureDeviceAddress(device, &address));
    }

    internal static AccelerationStructureBuildGeometryInfoKHR Info(AccelerationStructureTypeKHR type, AccelerationStructureGeometryKHR* geometries, uint count) => new()
    {
        SType = StructureType.AccelerationStructureBuildGeometryInfoKhr, Type = type, Mode = BuildAccelerationStructureModeKHR.BuildKhr,
        Flags = BuildAccelerationStructureFlagsKHR.PreferFastTraceBitKhr |
            (type == AccelerationStructureTypeKHR.BottomLevelKhr ? BuildAccelerationStructureFlagsKHR.AllowCompactionBitKhr : 0),
        GeometryCount = count, PGeometries = geometries
    };

    internal static AccelerationStructureBuildSizesInfoKHR Measure(Gpu gpu, AccelerationStructureBuildGeometryInfoKHR info, uint* counts)
    {
        var sizes = new AccelerationStructureBuildSizesInfoKHR { SType = StructureType.AccelerationStructureBuildSizesInfoKhr };
        gpu.Device.AccelerationStructures!.GetAccelerationStructureBuildSizes(gpu.Device.Device, AccelerationStructureBuildTypeKHR.DeviceKhr, &info, counts, &sizes);
        return sizes;
    }

    internal static void DisposeLater(Gpu gpu, AccelerationStructureKHR handle) =>
        gpu.AfterFrame(() => gpu.Device.AccelerationStructures!.DestroyAccelerationStructure(gpu.Device.Device, handle, null));
}
