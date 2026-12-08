using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Terrain.Chunks;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>Session-owned shared GPU storage. All methods run on the graphics thread.</summary>
internal sealed class GlChunkMeshFactory : IChunkGpuMeshFactory, IDisposable
{
    private readonly GL _gl;
    internal MeshPageAllocator Allocator { get; }
    private readonly Dictionary<int, GlMeshSlab> _slabs = new();
    private readonly ChunkCommandList _commands;
    private readonly Stack<int> _freeSlots = new();
    private ChunkTransform[] _transforms = new ChunkTransform[4096];
    private int _nextSlot;
    private uint _chunkBuffer, _vao;
    private bool _disposed;
    internal long DrawCalls { get; private set; }
    internal long Commands { get; private set; }
    internal long SubmittedChunks { get; private set; }
    internal long UploadDeferrals { get; set; }
    private long _peakReserved, _peakPadding;
    private static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    // Two 16-byte rows match std430 and leave space for future chunk metadata. The origin is in whole blocks so the
    // shader can subtract the camera's block exactly (camera-relative rendering, see CameraOrigin).
    [StructLayout(LayoutKind.Sequential)]
    internal struct ChunkTransform { public int OriginX, OriginY, OriginZ; public float Scale; public Vector4 Reserved; }

    public GlChunkMeshFactory(GL gl, int slabBytes = MeshPageAllocator.SlabBytes, int pageFaces = MeshPageAllocator.PageFaces)
    {
        _gl = gl;
        if (slabBytes > gl.GetInteger((GetPName)0x90DE))
            throw new NotSupportedException("Slab exceeds GL_MAX_SHADER_STORAGE_BLOCK_SIZE.");
        Allocator = new(slabBytes, pageFaces);
        _commands = new(pageFaces);
    }

    internal void UpdateBudget(ulong? availableBytes)
    {
        ulong owned = (ulong)Allocator.ReservedBytes + (ulong)_slabs.Count * (ulong)Allocator.PagesPerSlab * 16;
        ulong metadata = (ulong)_transforms.Length * 32;
        if (_chunkBuffer != 0) owned += metadata;
        Allocator.MaxSlabs = MeshSlabBudget.SlabLimit(availableBytes, owned, metadata, Allocator.BytesPerSlab, Allocator.PagesPerSlab);
        foreach (int id in Allocator.RetireEmpty(Now))
            if (_slabs.Remove(id, out var slab)) { slab.Dispose(); _commands.Remove(id); }
    }

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces) => Create(faces, Matrix4x4.Identity);

    public unsafe IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (faces.Length == 0 || faces.Length % 2 != 0) throw new ArgumentException("Expected packed faces.", nameof(faces));
        if (model.M11 != model.M22 || model.M11 != model.M33 || model.M12 != 0 || model.M13 != 0 ||
            model.M21 != 0 || model.M23 != 0 || model.M31 != 0 || model.M32 != 0 || model.M14 != 0 || model.M24 != 0 || model.M34 != 0 || model.M44 != 1)
            throw new ArgumentException("Chunk transform must be uniform scale plus translation.", nameof(model));
        if (!float.IsInteger(model.M41) || !float.IsInteger(model.M42) || !float.IsInteger(model.M43))
            throw new ArgumentException("Chunk origin must be whole blocks.", nameof(model));
        if (!Allocator.TryAllocate(faces.Length / 2, out var allocation)) throw new MeshPageCapacityException();
        int slot = -1;
        try
        {
            if (_vao == 0) _vao = _gl.GenVertexArray();
            if (_chunkBuffer == 0) { _chunkBuffer = _gl.GenBuffer(); ResizeTransforms(); }
            slot = _freeSlots.TryPop(out int reuse) ? reuse : _nextSlot++;
            if (slot == _transforms.Length)
            {
                Array.Resize(ref _transforms, checked(_transforms.Length * 2));
                ResizeTransforms();
            }
            _transforms[slot] = new() { OriginX = (int)model.M41, OriginY = (int)model.M42, OriginZ = (int)model.M43, Scale = model.M11 };
            WriteTransform(slot);
            int offset = 0;
            foreach (var run in allocation!.Runs)
            {
                if (!_slabs.TryGetValue(run.SlabId, out var slab))
                {
                    slab = new(_gl, Allocator.BytesPerSlab, Allocator.PagesPerSlab);
                    _slabs.Add(run.SlabId, slab);
                    _commands.Register(run.SlabId, Allocator.PagesPerSlab);
                }
                slab.Upload(run.FirstPage * Allocator.FacesPerPage * 8, faces.Slice(offset, run.UsedFaces * 2));
                offset += run.UsedFaces * 2;
            }
            _peakReserved = Math.Max(_peakReserved, Allocator.ReservedBytes);
            _peakPadding = Math.Max(_peakPadding, Allocator.PaddingBytes);
            return new GlChunkMesh(this, allocation, slot);
        }
        catch
        {
            Allocator.Free(allocation!, Now);
            if (slot >= 0) { _transforms[slot] = default; WriteTransform(slot); _freeSlots.Push(slot); }
            throw;
        }
    }

    // Remeshing creates a new handle; publishing retires the old handle only after the current draw.
    public void Update(IChunkGpuMesh mesh, ReadOnlySpan<uint> faces) => throw new NotSupportedException("Replace page allocations instead of mutating live meshes.");

    private unsafe void ResizeTransforms()
    {
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _chunkBuffer);
        fixed (ChunkTransform* data = _transforms)
            _gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)(_transforms.Length * 32), data, BufferUsageARB.DynamicDraw);
    }

    private unsafe void WriteTransform(int slot)
    {
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _chunkBuffer);
        fixed (ChunkTransform* data = &_transforms[slot])
            _gl.BufferSubData(BufferTargetARB.ShaderStorageBuffer, slot * 32, 32, data);
    }

    internal void Release(GlChunkMesh mesh)
    {
        if (_disposed) return;
        Allocator.Free(mesh.Allocation, Now);
        _transforms[mesh.Slot] = default;
        WriteTransform(mesh.Slot);
        _freeSlots.Push(mesh.Slot);
    }

    internal void BeginDraw() => _commands.Begin();
    internal void AddDraw(GlChunkMesh mesh)
    {
        ObjectDisposedException.ThrowIf(mesh.Disposed, mesh);
        _commands.Add(mesh.Allocation, mesh.Slot);
        SubmittedChunks++;
    }

    internal void Draw()
    {
        if (_vao == 0) return;
        _gl.BindVertexArray(_vao);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 1, _chunkBuffer);
        foreach (var batch in _commands.Visible)
        {
            _slabs[batch.SlabId].Draw(CollectionsMarshal.AsSpan(batch.Commands));
            DrawCalls++; Commands += batch.Commands.Count;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Console.WriteLine($"[Paged meshes] slabBytes={Allocator.BytesPerSlab} pageFaces={Allocator.FacesPerPage} peakReserved={_peakReserved} peakPadding={_peakPadding} draws={DrawCalls} commands={Commands} chunks={SubmittedChunks} deferred={UploadDeferrals}");
        foreach (var slab in _slabs.Values) slab.Dispose();
        _slabs.Clear();
        _gl.DeleteBuffer(_chunkBuffer); _gl.DeleteVertexArray(_vao);
        _disposed = true;
    }
}

internal sealed class MeshPageCapacityException : Exception;
