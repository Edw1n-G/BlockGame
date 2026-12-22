using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>
/// Everything rays can meet in this frame (a top-level acceleration structure). There is one for all shaders; it is
/// empty until the first <see cref="Build"/>, and stays as it is until the next. Main thread only.
/// </summary>
public sealed unsafe class RayScene : IDisposable
{
    private readonly Gpu _gpu;
    private readonly List<AccelerationStructureInstanceKHR> _things = [];
    private GpuBuffer? _storage, _scratch;
    private uint _capacity;

    internal AccelerationStructureKHR Handle { get; private set; }

    internal RayScene(Gpu gpu)
    {
        _gpu = gpu;
        Build();
    }

    /// <summary>Puts a shape into the next <see cref="Build"/>.</summary>
    /// <param name="place">From the shape's space to that of the rays.</param>
    /// <param name="kinds">Bits a ray can choose by; it only meets things that share one with its own mask.</param>
    public void Add(RayShape shape, in Matrix4x4 place, byte kinds)
    {
        var thing = new AccelerationStructureInstanceKHR
        {
            Mask = kinds, Flags = GeometryInstanceFlagsKHR.TriangleFacingCullDisableBitKhr, AccelerationStructureReference = shape.Address
        };
        // Three rows of a matrix for column vectors, so the game's matrices are turned over.
        ReadOnlySpan<float> rows =
        [
            place.M11, place.M21, place.M31, place.M41,
            place.M12, place.M22, place.M32, place.M42,
            place.M13, place.M23, place.M33, place.M43
        ];
        rows.CopyTo(new Span<float>(thing.Transform.Matrix, 12));
        _things.Add(thing);
    }

    /// <summary>Replaces the scene by what was added since the last build, in order with the frame's other work.</summary>
    public void Build()
    {
        uint count = (uint)_things.Count;
        var things = _gpu.Upload<AccelerationStructureInstanceKHR>(CollectionsMarshal.AsSpan(_things));
        _things.Clear();
        var geometry = new AccelerationStructureGeometryKHR { SType = StructureType.AccelerationStructureGeometryKhr, GeometryType = GeometryTypeKHR.InstancesKhr };
        geometry.Geometry.Instances = new()
        {
            SType = StructureType.AccelerationStructureGeometryInstancesDataKhr, Data = new() { DeviceAddress = RayBuild.AddressOf(_gpu, things) }
        };
        var info = RayBuild.Info(AccelerationStructureTypeKHR.TopLevelKhr, &geometry, 1);
        if (_storage == null || count > _capacity)
        {
            Release();
            _capacity = Math.Max(64, count * 2);
            uint capacity = _capacity;
            _storage = new(_gpu, RayBuild.Measure(_gpu, info, &capacity).AccelerationStructureSize);
            (Handle, _) = RayBuild.Create(_gpu, _storage, AccelerationStructureTypeKHR.TopLevelKhr);
        }
        info.DstAccelerationStructure = Handle;
        info.ScratchData.DeviceAddress = Scratch(RayBuild.Measure(_gpu, info, &count).BuildScratchSize);
        var range = new AccelerationStructureBuildRangeInfoKHR(count);
        var ranges = &range;
        _gpu.Device.AccelerationStructures!.CmdBuildAccelerationStructures(_gpu.BeginCopy(), 1, &info, &ranges);
    }

    /// <summary>Address of working memory for a build; the next build may use the same.</summary>
    internal ulong Scratch(ulong size)
    {
        if (_scratch == null || _scratch.Size < size)
        {
            _scratch?.Dispose();
            _scratch = new(_gpu, Math.Max(size, 1 << 20));
        }
        return RayBuild.AddressOf(_gpu, _scratch);
    }

    private void Release()
    {
        if (_storage == null) return;
        RayBuild.DisposeLater(_gpu, Handle);
        _storage.Dispose();
    }

    public void Dispose()
    {
        Release();
        _scratch?.Dispose();
    }
}
