using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>
/// Everything rays can meet in this frame (a top-level acceleration structure). There is one for all shaders; it is
/// empty until the first <see cref="Build"/>, and stays as it is until the next. What moves is added anew each frame
/// (<see cref="Add"/>), what stands still only once (<see cref="Keep"/>). Main thread only.
/// </summary>
public sealed unsafe class RayScene : IDisposable
{
    private readonly Gpu _gpu;
    private readonly List<AccelerationStructureInstanceKHR> _things = [], _kept = [];
    // The shapes of _kept, each of which knows its place in it.
    private readonly List<RayShape> _keptShapes = [];
    private GpuBuffer? _storage, _scratch;
    private uint _capacity;
    // The most working memory a build has asked for lately, and for how many builds that has been watched.
    private ulong _scratchNeeded;
    private int _scratchBuilds;
    private const int ScratchWatched = 256;
    // Shapes whose real size is asked for, a batch per query pool, and pools that are free again.
    private readonly List<RayShape> _built = [];
    private readonly Queue<(QueryPool Pool, RayShape[] Shapes, long Frame)> _asked = new();
    private readonly Stack<QueryPool> _pools = new();
    private const int PoolSize = 128;

    internal AccelerationStructureKHR Handle { get; private set; }

    internal RayScene(Gpu gpu)
    {
        _gpu = gpu;
        Build();
    }

    /// <summary>Puts a shape into the next <see cref="Build"/>.</summary>
    /// <param name="place">From the shape's space to that of the rays.</param>
    /// <param name="kinds">Bits a ray can choose by; it only meets things that share one with its own mask.</param>
    public void Add(RayShape shape, in Matrix4x4 place, byte kinds) => _things.Add(Describe(shape, place, kinds));

    /// <summary>Puts a shape into every <see cref="Build"/> until it is disposed, or moves one that is there already.</summary>
    public void Keep(RayShape shape, in Matrix4x4 place, byte kinds)
    {
        var thing = Describe(shape, place, kinds);
        if (shape.KeptAt >= 0) { _kept[shape.KeptAt] = thing; return; }
        shape.KeptAt = _kept.Count;
        _kept.Add(thing);
        _keptShapes.Add(shape);
    }

    // The last one takes the place of the one that goes.
    internal void Drop(RayShape shape)
    {
        int at = shape.KeptAt, last = _kept.Count - 1;
        if (at < 0) return;
        (_kept[at], _keptShapes[at]) = (_kept[last], _keptShapes[last]);
        _keptShapes[at].KeptAt = at;
        _kept.RemoveAt(last);
        _keptShapes.RemoveAt(last);
        shape.KeptAt = -1;
    }

    /// <summary>The same for many things at once that were described before.</summary>
    internal void Add(ReadOnlySpan<AccelerationStructureInstanceKHR> things) => _things.AddRange(things);

    internal static AccelerationStructureInstanceKHR Describe(RayShape shape, in Matrix4x4 place, byte kinds)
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
        return thing;
    }

    /// <summary>Replaces the scene by what is kept and what was added since the last build, in order with the frame's other work.</summary>
    public void Build()
    {
        int kept = _kept.Count;
        _kept.AddRange(_things);
        uint count = (uint)_kept.Count;
        var things = _gpu.Upload<AccelerationStructureInstanceKHR>(CollectionsMarshal.AsSpan(_kept));
        _kept.RemoveRange(kept, _things.Count);
        _things.Clear();
        var geometry = new AccelerationStructureGeometryKHR { SType = StructureType.AccelerationStructureGeometryKhr, GeometryType = GeometryTypeKHR.InstancesKhr };
        geometry.Geometry.Instances = new()
        {
            SType = StructureType.AccelerationStructureGeometryInstancesDataKhr, Data = new() { DeviceAddress = RayBuild.AddressOf(_gpu, things) }
        };
        var info = RayBuild.Info(AccelerationStructureTypeKHR.TopLevelKhr, &geometry, 1);
        if (_storage == null || count > _capacity || _capacity > SpareFor(count * 2))
        {
            Release();
            _capacity = SpareFor(count);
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

    // Some more than now, so that the storage lasts while the scene grows.
    private static uint SpareFor(uint count) => Math.Max(64, count + count / 4);

    internal void CompactLater(ReadOnlySpan<RayShape> shapes) => _built.AddRange(shapes);

    /// <summary>
    /// Gives back the memory that finished shapes do not need. Call once per frame before anything is added: the shapes move.
    /// </summary>
    public void Compact()
    {
        var sizes = stackalloc ulong[PoolSize];
        while (_asked.TryPeek(out var batch) && batch.Frame <= _gpu.FinishedFrame)
        {
            _asked.Dequeue();
            uint count = (uint)batch.Shapes.Length;
            VulkanDevice.Check(_gpu.Device.Vk.GetQueryPoolResults(_gpu.Device.Device, batch.Pool, 0, count, count * sizeof(ulong), sizes, sizeof(ulong), QueryResultFlags.Result64Bit));
            for (int i = 0; i < batch.Shapes.Length; i++)
                if (batch.Shapes[i] is { IsDisposed: false } shape)
                {
                    shape.Compact(sizes[i]);
                    if (shape.KeptAt >= 0) CollectionsMarshal.AsSpan(_kept)[shape.KeptAt].AccelerationStructureReference = shape.Address;
                }
            _pools.Push(batch.Pool);
        }
        // What was built since the last call.
        _built.RemoveAll(s => s.IsDisposed);
        for (int first = 0; first < _built.Count; first += PoolSize)
        {
            var shapes = _built.GetRange(first, Math.Min(PoolSize, _built.Count - first)).ToArray();
            if (!_pools.TryPop(out var pool))
            {
                var info = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.AccelerationStructureCompactedSizeKhr, QueryCount = PoolSize };
                VulkanDevice.Check(_gpu.Device.Vk.CreateQueryPool(_gpu.Device.Device, &info, null, &pool));
            }
            RayShape.AskSizes(_gpu, shapes, pool);
            _asked.Enqueue((pool, shapes, _gpu.Frame));
        }
        _built.Clear();
    }

    /// <summary>Address of working memory for a build; the next build may use the same.</summary>
    internal ulong Scratch(ulong size)
    {
        _scratchNeeded = Math.Max(_scratchNeeded, size);
        bool tooLarge = false;
        if (++_scratchBuilds == ScratchWatched)
        {
            tooLarge = _scratch?.Size > Math.Max(_scratchNeeded * 2, 1 << 20);
            (_scratchNeeded, _scratchBuilds) = (size, 0);
        }
        if (_scratch == null || _scratch.Size < size || tooLarge)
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
        foreach (var pool in _pools.Concat(_asked.Select(a => a.Pool))) _gpu.Device.Vk.DestroyQueryPool(_gpu.Device.Device, pool, null);
    }
}
