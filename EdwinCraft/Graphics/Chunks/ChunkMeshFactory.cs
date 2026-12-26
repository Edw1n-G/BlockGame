using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>Session-owned shared GPU storage for chunk meshes. All methods run on the graphics thread.</summary>
internal sealed class ChunkMeshFactory : IChunkGpuMeshFactory, IDisposable
{
    private readonly Gpu _gpu;
    internal MeshPageAllocator Allocator { get; }
    private readonly Dictionary<int, GpuBuffer> _slabs = new();
    // Kept between uploads: the parts of one mesh, copied together.
    private readonly List<(Buffer Slab, BufferCopy Part)> _parts = new();
    private bool _disposed;
    // EDWINCRAFT_DIRECTION_CULLING=off draws every direction, to compare cost and image on the same build.
    private readonly bool _cullDirections =
        !string.Equals(Environment.GetEnvironmentVariable("EDWINCRAFT_DIRECTION_CULLING"), "off", StringComparison.OrdinalIgnoreCase);
    /// <summary>Chooses and draws what is visible.</summary>
    internal LodCuller Culler { get; }
    internal long Commands { get; private set; }
    internal long SubmittedChunks { get; private set; }
    internal long UploadDeferrals { get; private set; }
    private long _peakReserved, _peakPadding;
    private static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    public ChunkMeshFactory(Gpu gpu, int slabBytes = MeshPageAllocator.SlabBytes, int pageFaces = MeshPageAllocator.PageFaces)
    {
        _gpu = gpu;
        if ((uint)slabBytes > gpu.Device.Properties.Limits.MaxStorageBufferRange)
            throw new NotSupportedException("The graphics card cannot read a whole mesh slab in a shader.");
        Allocator = new(slabBytes, pageFaces);
        Culler = new(gpu, this);
        gpu.MemoryParts[nameof(ChunkMeshFactory)] = () =>
        {
            long page = (long)Allocator.FacesPerPage * 8;
            return
            [
                ("Near chunks (LOD0)", (Allocator.UsedPages - Allocator.FarPages) * page), ("Far chunks (LOD1 and up)", Allocator.FarPages * page),
                ("Free pages", Allocator.ReservedBytes - Allocator.UsedPages * page)
            ];
        };
    }

    /// <summary>Whether a mesh of <paramref name="faces"/> for <paramref name="use"/> fits into free pages now.</summary>
    internal bool CanUpload(int faces, MeshUse use)
    {
        if (Allocator.CanAllocate(faces, use)) return true;
        UploadDeferrals++;
        return false;
    }

    internal void UpdateBudget(ulong? availableBytes)
    {
        ulong owned = (ulong)Allocator.ReservedBytes + (ulong)_slabs.Count * (ulong)Allocator.PagesPerSlab * MeshSlabBudget.CommandBytesPerPage;
        Allocator.MaxSlabs = MeshSlabBudget.SlabLimit(availableBytes, owned, 0, Allocator.BytesPerSlab, Allocator.PagesPerSlab);
        foreach (int id in Allocator.RetireEmpty(Now))
            if (_slabs.Remove(id, out var slab)) { slab.Dispose(); Culler.RemoveSlab(id); }
    }

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces) => Create(faces, Matrix4x4.Identity);

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model) => Create(faces, model, smooth: false);

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model, bool smooth) => Create(faces, model, smooth, default);

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model, FaceGroups groups) => Create(faces, model, smooth: false, groups);

    // The shader takes origin and scale from the chunk's place in the node array, so model only says whether it is far terrain.
    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model, bool smooth, FaceGroups groups, int skirtStart = -1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (faces.Length == 0 || faces.Length % 2 != 0) throw new ArgumentException("Expected packed faces.", nameof(faces));
        // A triangle is two records; pages hold an even number of records, so no triangle spans two draw commands.
        if (groups.IsGrouped && groups.Start(FaceGroups.Count) != (skirtStart >= 0 ? skirtStart : faces.Length / 2)) throw new ArgumentException("Groups do not cover the mesh.", nameof(groups));
        if (smooth && faces.Length % 4 != 0) throw new ArgumentException("Expected whole smooth triangles.", nameof(faces));
        if (skirtStart >= 0 && (skirtStart >= faces.Length / 2 || smooth && skirtStart % 2 != 0)) throw new ArgumentException("Skirts must start at a triangle inside the mesh.", nameof(skirtStart));
        if (!Allocator.TryAllocate(faces.Length / 2, out var allocation, far: model.M11 > 1)) throw new MeshPageCapacityException();
        try
        {
            var staged = _gpu.Upload(faces);
            ulong offset = 0;
            _parts.Clear();
            foreach (var run in allocation!.Runs)
            {
                if (!_slabs.TryGetValue(run.SlabId, out var slab)) _slabs.Add(run.SlabId, slab = new(_gpu, (ulong)Allocator.BytesPerSlab));
                ulong bytes = (ulong)run.UsedFaces * 8;
                _parts.Add((slab.Handle, new(staged.Offset + offset, (ulong)run.FirstPage * (ulong)Allocator.FacesPerPage * 8, bytes)));
                offset += bytes;
            }
            foreach (var slab in _parts.GroupBy(p => p.Slab.Handle)) _gpu.Copy(staged.Buffer, new Buffer(slab.Key), [.. slab.Select(p => p.Part)]);
            _peakReserved = Math.Max(_peakReserved, Allocator.ReservedBytes);
            _peakPadding = Math.Max(_peakPadding, Allocator.PaddingBytes);
            return new ChunkMesh(this, allocation) { Smooth = smooth, Groups = groups, SkirtStart = skirtStart };
        }
        catch
        {
            Allocator.Free(allocation!, Now);
            throw;
        }
    }

    // Remeshing creates a new handle; publishing retires the old handle only after the current draw.
    public void Update(IChunkGpuMesh mesh, ReadOnlySpan<uint> faces) => throw new NotSupportedException("Replace page allocations instead of mutating live meshes.");

    internal GpuBuffer FaceBuffer(int slabId) => _slabs[slabId];

    /// <summary>Culls and draws on the GPU (see <see cref="LodCuller.Render"/>).</summary>
    internal void Render(in Frustum frustum, Vector3 camera, LodCuller.Target? target, Shader terrain, in DrawState state)
    {
        Culler.Render(frustum, camera, _cullDirections, target, terrain, state);
        SubmittedChunks += Culler.FrameChunks;
        Commands += Culler.FrameCommands;
    }

    internal void Release(ChunkMesh mesh)
    {
        if (!_disposed) Allocator.Free(mesh.Allocation, Now);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Console.WriteLine($"[Paged meshes] slabBytes={Allocator.BytesPerSlab} pageFaces={Allocator.FacesPerPage} peakReserved={_peakReserved} peakPadding={_peakPadding} commands={Commands} chunks={SubmittedChunks} deferred={UploadDeferrals}");
        _gpu.MemoryParts.Remove(nameof(ChunkMeshFactory));
        Culler.Dispose();
        foreach (var slab in _slabs.Values) slab.Dispose();
        _slabs.Clear();
        _disposed = true;
    }
}

internal sealed class MeshPageCapacityException : Exception;
