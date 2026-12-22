using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>Session-owned shared GPU storage. All methods run on the graphics thread.</summary>
internal sealed class GlChunkMeshFactory : IChunkGpuMeshFactory, IDisposable
{
    private readonly GL _gl;
    internal MeshPageAllocator Allocator { get; }
    private readonly Dictionary<int, GlMeshSlab> _slabs = new();
    private readonly ChunkCommandList _commands;
    // Null falls back to glBufferSubData, which some drivers serialize against in-flight draws of the slab.
    private readonly GlStagingBuffer? _staging;
    private readonly Stack<int> _freeSlots = new();
    private ChunkTransform[] _transforms = new ChunkTransform[4096];
    private int _nextSlot;
    private uint _chunkBuffer, _vao;
    private bool _disposed;
    // EDWINCRAFT_DIRECTION_CULLING=off draws every direction, to compare cost and image on the same build.
    private readonly bool _cullDirections =
        !string.Equals(Environment.GetEnvironmentVariable("EDWINCRAFT_DIRECTION_CULLING"), "off", StringComparison.OrdinalIgnoreCase);
    private CameraOrigin _camera;
    /// <summary>
    /// GPU culling (see <see cref="GlLodCuller"/>); null when EDWINCRAFT_GPU_CULLING=off keeps culling, sorting and
    /// command building on the CPU, as a reference and for drivers with trouble.
    /// </summary>
    internal GlLodCuller? Culler { get; private set; }
    private Vector3 _cameraPosition;
    internal long DrawCalls { get; private set; }
    internal long Commands { get; private set; }
    internal long SubmittedChunks { get; private set; }
    internal long UploadDeferrals { get; set; }
    private long _peakReserved, _peakPadding;
    private static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    // Two 16-byte rows match std430 and leave space for future chunk metadata. The origin is in whole blocks so the
    // shader can subtract the camera's block exactly (camera-relative rendering, see CameraOrigin).
    // HiddenOctants: bit i hides the faces in octant i (LodTree.Children order), where a child one level down draws.
    // Flags: bit 0 = smooth far-terrain triangles (SurfaceNets records) instead of block faces.
    [StructLayout(LayoutKind.Sequential)]
    internal struct ChunkTransform
    {
        public int OriginX, OriginY, OriginZ; public float Scale;
        public uint HiddenOctants, Flags, Reserved1, Reserved2;
    }

    internal const uint SmoothFlag = 1;

    public GlChunkMeshFactory(GL gl, int slabBytes = MeshPageAllocator.SlabBytes, int pageFaces = MeshPageAllocator.PageFaces)
    {
        _gl = gl;
        if (slabBytes > gl.GetInteger((GetPName)0x90DE))
            throw new NotSupportedException("Slab exceeds GL_MAX_SHADER_STORAGE_BLOCK_SIZE.");
        Allocator = new(slabBytes, pageFaces);
        _commands = new(pageFaces);
        _staging = GlStagingBuffer.TryCreate(gl);
        if (!string.Equals(Environment.GetEnvironmentVariable("EDWINCRAFT_GPU_CULLING"), "off", StringComparison.OrdinalIgnoreCase))
            Culler = new(gl, this);
    }

    internal bool UsesStaging => _staging != null;
    internal long StagingDeferrals { get; private set; }

    /// <summary>Staged bytes per upload: the 32-byte chunk transform, then the packed faces.</summary>
    private static int StagedBytes(int faces) => checked(32 + faces * 8);

    /// <summary>Frees staging space of copies the GPU finished. Call once per frame before uploads.</summary>
    internal void BeginUploads() => _staging?.Reclaim();

    /// <summary>Fences this frame's staged copies.</summary>
    internal void EndUploads() => _staging?.EndFrame();

    /// <summary>Whether a mesh of <paramref name="faces"/> for <paramref name="use"/> fits into free pages and free staging space now.</summary>
    internal bool CanUpload(int faces, MeshUse use)
    {
        if (!Allocator.CanAllocate(faces, use)) { UploadDeferrals++; return false; }
        if (faces == 0 || _staging == null || _staging.CanReserve(StagedBytes(faces))) return true;
        StagingDeferrals++;
        return false;
    }

    internal void UpdateBudget(ulong? availableBytes)
    {
        ulong owned = (ulong)Allocator.ReservedBytes + (ulong)_slabs.Count * (ulong)Allocator.PagesPerSlab * MeshSlabBudget.CommandBytesPerPage;
        ulong metadata = (ulong)_transforms.Length * 32;
        if (_chunkBuffer != 0) owned += metadata;
        Allocator.MaxSlabs = MeshSlabBudget.SlabLimit(availableBytes, owned, metadata, Allocator.BytesPerSlab, Allocator.PagesPerSlab);
        foreach (int id in Allocator.RetireEmpty(Now))
            if (_slabs.Remove(id, out var slab)) { slab.Dispose(); _commands.Remove(id); Culler?.RemoveSlab(id); }
    }

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces) => Create(faces, Matrix4x4.Identity);

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model) => Create(faces, model, smooth: false);

    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model, bool smooth) => Create(faces, model, smooth, default);


    public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model, FaceGroups groups) => Create(faces, model, smooth: false, groups);

    public unsafe IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model, bool smooth, FaceGroups groups, int skirtStart = -1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (faces.Length == 0 || faces.Length % 2 != 0) throw new ArgumentException("Expected packed faces.", nameof(faces));
        // A triangle is two records; pages hold an even number of records, so no triangle spans two draw commands.
        if (groups.IsGrouped && groups.Start(FaceGroups.Count) != (skirtStart >= 0 ? skirtStart : faces.Length / 2)) throw new ArgumentException("Groups do not cover the mesh.", nameof(groups));
        if (smooth && faces.Length % 4 != 0) throw new ArgumentException("Expected whole smooth triangles.", nameof(faces));
        if (skirtStart >= 0 && (skirtStart >= faces.Length / 2 || smooth && skirtStart % 2 != 0)) throw new ArgumentException("Skirts must start at a triangle inside the mesh.", nameof(skirtStart));
        if (model.M11 != model.M22 || model.M11 != model.M33 || model.M12 != 0 || model.M13 != 0 ||
            model.M21 != 0 || model.M23 != 0 || model.M31 != 0 || model.M32 != 0 || model.M14 != 0 || model.M24 != 0 || model.M34 != 0 || model.M44 != 1)
            throw new ArgumentException("Chunk transform must be uniform scale plus translation.", nameof(model));
        if (!float.IsInteger(model.M41) || !float.IsInteger(model.M42) || !float.IsInteger(model.M43))
            throw new ArgumentException("Chunk origin must be whole blocks.", nameof(model));
        if (!Allocator.TryAllocate(faces.Length / 2, out var allocation, far: model.M11 > 1)) throw new MeshPageCapacityException();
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
            _transforms[slot] = new() { OriginX = (int)model.M41, OriginY = (int)model.M42, OriginZ = (int)model.M43, Scale = model.M11,
                Flags = smooth ? SmoothFlag : 0 };
            int staged = -1;
            if (_staging != null)
            {
                staged = _staging.TryReserve(StagedBytes(faces.Length / 2));
                if (staged < 0) throw new MeshPageCapacityException();
                _staging.Write(staged, new ReadOnlySpan<ChunkTransform>(in _transforms[slot]));
                _staging.CopyTo(_chunkBuffer, staged, slot * 32, 32);
                _staging.Write(staged + 32, faces);
            }
            else WriteTransform(slot);
            int offset = 0;
            foreach (var run in allocation!.Runs)
            {
                if (!_slabs.TryGetValue(run.SlabId, out var slab))
                {
                    slab = new(_gl, Allocator.BytesPerSlab, Allocator.PagesPerSlab);
                    _slabs.Add(run.SlabId, slab);
                    _commands.Register(run.SlabId, Allocator.PagesPerSlab);
                }
                int destination = run.FirstPage * Allocator.FacesPerPage * 8;
                if (staged >= 0) _staging!.CopyTo(slab.FaceBuffer, staged + 32 + offset * 4, destination, run.UsedFaces * 8);
                else slab.Upload(destination, faces.Slice(offset, run.UsedFaces * 2));
                offset += run.UsedFaces * 2;
            }
            _peakReserved = Math.Max(_peakReserved, Allocator.ReservedBytes);
            _peakPadding = Math.Max(_peakPadding, Allocator.PaddingBytes);
            return new GlChunkMesh(this, allocation, slot) { Smooth = smooth, Groups = groups, SkirtStart = skirtStart };
        }
        catch
        {
            Allocator.Free(allocation!, Now);
            // No draw command references a free slot, so its GPU transform needs no clearing.
            if (slot >= 0) { _transforms[slot] = default; _freeSlots.Push(slot); }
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

    internal uint FaceBuffer(int slabId) => _slabs[slabId].FaceBuffer;

    /// <summary>Writes part of a GPU buffer in command order, through the staging ring when it has room.</summary>
    internal unsafe void Write<T>(uint buffer, int offset, ReadOnlySpan<T> data) where T : unmanaged
    {
        int bytes = data.Length * sizeof(T);
        int staged = _staging?.TryReserve(bytes) ?? -1;
        if (staged >= 0)
        {
            _staging!.Write(staged, data);
            _staging.CopyTo(buffer, staged, offset, bytes);
            return;
        }
        _gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, buffer);
        fixed (T* source = data) _gl.BufferSubData(BufferTargetARB.CopyWriteBuffer, offset, (nuint)bytes, source);
    }

    /// <summary>Culls and draws on the GPU (see <see cref="GlLodCuller.Render"/>).</summary>
    internal void RenderCulled(in Frustum frustum, Vector3 camera, GlLodCuller.Target? target, Action useTerrain)
    {
        Culler!.Render(frustum, camera, _cullDirections, target, useTerrain);
        FrameCommands = Culler.FrameCommands;
        SubmittedChunks += Culler.FrameChunks;
        Commands += FrameCommands;
    }

    private unsafe void WriteTransform(int slot)
    {
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _chunkBuffer);
        fixed (ChunkTransform* data = &_transforms[slot])
            _gl.BufferSubData(BufferTargetARB.ShaderStorageBuffer, slot * 32, 32, data);
    }

    /// <summary>
    /// Hides the faces of a LOD1 mesh in the octants whose LOD0 child already draws, so both levels never cover the
    /// same space (z-fighting). Writes the chunk metadata only when the mask changed.
    /// </summary>
    internal void SetHiddenOctants(GlChunkMesh mesh, byte mask)
    {
        ObjectDisposedException.ThrowIf(mesh.Disposed, mesh);
        // The CPU path does not know its neighbors' levels: skirts stay on at all six sides (bits 8-13, see lod.comp).
        uint value = mask | (mesh.SkirtStart >= 0 ? 0x3F00u : 0u);
        if (_transforms[mesh.Slot].HiddenOctants == value) return;
        // Only the octant bits change; the flags stay as uploaded.
        _transforms[mesh.Slot].HiddenOctants = value;
        WriteTransform(mesh.Slot);
    }

    internal void Release(GlChunkMesh mesh)
    {
        if (_disposed) return;
        Allocator.Free(mesh.Allocation, Now);
        // Commands are rebuilt from live meshes each frame, so a freed slot is never read before Create rewrites it.
        _transforms[mesh.Slot] = default;
        _freeSlots.Push(mesh.Slot);
    }

    /// <summary>Draw commands and face records of the current frame.</summary>
    internal int FrameCommands { get; private set; }
    internal long FrameFaces => Culler?.FrameFaces ?? _commands.Faces;

    /// <param name="camera">
    /// The culling camera (the player's, also while the debug camera is on): directions facing away from it are skipped.
    /// </param>
    internal void BeginDraw(Vector3 camera)
    {
        _commands.Begin();
        _cameraPosition = camera;
        _camera = CameraOrigin.From(camera);
    }

    /// <summary>Camera position in cells from a chunk's lowest corner, at the copy of the chunk the shader draws.</summary>
    private Vector3 CameraInCells(in ChunkTransform chunk)
    {
        int x = chunk.OriginX, z = chunk.OriginZ;
        if (WorldWrap.Enabled)
        {
            float half = 8 * chunk.Scale;
            x = (int)(WorldWrap.NearestImage(x + half, _cameraPosition.X) - half);
            z = (int)(WorldWrap.NearestImage(z + half, _cameraPosition.Z) - half);
        }
        return -_camera.Relative(x, chunk.OriginY, z, Vector3.Zero) / chunk.Scale;
    }

    internal void AddDraw(GlChunkMesh mesh)
    {
        ObjectDisposedException.ThrowIf(mesh.Disposed, mesh);
        if (mesh.Groups.IsGrouped && _cullDirections)
        {
            var camera = CameraInCells(_transforms[mesh.Slot]);
            _commands.Add(mesh.Allocation, mesh.Slot, mesh.Groups, mesh.Smooth ? FaceGroups.SmoothVisibleMask(camera) : FaceGroups.VisibleMask(camera),
                mesh.Smooth, mesh.Allocation.FaceCount);
        }
        else _commands.Add(mesh.Allocation, mesh.Slot, mesh.Smooth);
        SubmittedChunks++;
    }

    internal void Draw()
    {
        FrameCommands = 0;
        if (_vao == 0) return;
        _gl.BindVertexArray(_vao);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 1, _chunkBuffer);
        foreach (var batch in _commands.Visible)
        {
            _slabs[batch.SlabId].Draw(CollectionsMarshal.AsSpan(batch.Commands));
            DrawCalls++; Commands += batch.Commands.Count; FrameCommands += batch.Commands.Count;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Console.WriteLine($"[Paged meshes] slabBytes={Allocator.BytesPerSlab} pageFaces={Allocator.FacesPerPage} peakReserved={_peakReserved} peakPadding={_peakPadding} draws={DrawCalls} commands={Commands} chunks={SubmittedChunks} deferred={UploadDeferrals} upload={(_staging != null ? "staging" : "subdata")} stagingDeferred={StagingDeferrals}");
        Culler?.Dispose();
        _staging?.Dispose();
        foreach (var slab in _slabs.Values) slab.Dispose();
        _slabs.Clear();
        _gl.DeleteBuffer(_chunkBuffer); _gl.DeleteVertexArray(_vao);
        _disposed = true;
    }
}

internal sealed class MeshPageCapacityException : Exception;
