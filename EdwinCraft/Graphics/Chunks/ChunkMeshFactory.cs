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

    /// <summary>Whether a mesh of that many <paramref name="records"/> for <paramref name="use"/> fits into free pages now.</summary>
    internal bool CanUpload(int records, MeshUse use)
    {
        if (Allocator.CanAllocate(records, use)) return true;
        UploadDeferrals++;
        return false;
    }

    internal void UpdateBudget(ulong? availableBytes)
    {
        ulong owned = (ulong)Allocator.ReservedBytes + Culler.CommandBytes;
        Allocator.MaxSlabs = MeshSlabBudget.SlabLimit(availableBytes, owned, 0, Allocator.BytesPerSlab);
        foreach (int id in Allocator.RetireEmpty(Now))
            if (_slabs.Remove(id, out var slab)) { slab.Dispose(); Culler.RemoveSlab(id); }
    }

    // The shader takes origin and scale from the chunk's place in the node array, so the model only says whether it is far terrain.
    public IChunkGpuMesh Create(in MeshUpload mesh)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int records = mesh.Words.Length / 2;
        if (records == 0 || mesh.Words.Length % 2 != 0) throw new ArgumentException("Expected whole records.", nameof(mesh));
        // A smooth quad is two records; pages hold an even number of records, so none spans two draw commands.
        bool smooth = mesh.Format == MeshFormat.Smooth;
        if (smooth && records % 2 != 0) throw new ArgumentException("Expected whole smooth quads.", nameof(mesh));
        if (mesh.SkirtStart >= 0 && (mesh.SkirtStart >= records || smooth && mesh.SkirtStart % 2 != 0)) throw new ArgumentException("Skirts must start at a quad inside the mesh.", nameof(mesh));
        if (mesh.Groups.IsGrouped && mesh.Groups.Start(FaceGroups.Count) is var end && (mesh.SkirtStart >= 0 ? end != mesh.SkirtStart
            : (mesh.Format == MeshFormat.FarFaces ? (end + 1) / 2 : end + mesh.ModelCount) != (mesh.ShadowCount > 0 ? mesh.ShadowStart : records)))
            throw new ArgumentException("Groups do not cover the mesh.", nameof(mesh));
        if (!Allocator.TryAllocate(records, out var allocation, far: mesh.Model.M11 > 1)) throw new MeshPageCapacityException();
        try
        {
            var staged = _gpu.Upload(mesh.Words);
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
            return new ChunkMesh(this, allocation) 
            {
                Format = mesh.Format, Groups = mesh.Groups, SkirtStart = mesh.SkirtStart, ModelCount = mesh.ModelCount, ModelDetailCount = mesh.ModelDetailCount, ModelBlocks = mesh.ModelBlocks, ShadowStart = mesh.ShadowStart, ShadowCount = mesh.ShadowCount
            };
        }
        catch
        {
            Allocator.Free(allocation!, Now);
            throw;
        }
    }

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
