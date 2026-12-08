using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// Persistently mapped upload ring (GL 4.4 buffer storage). Mesh data is copied into mapped memory and moved
/// into the slabs with GPU-side <c>glCopyBufferSubData</c>, so writing a mesh never waits for draws that
/// still read the destination slab. Fences per frame tell when ring space may be overwritten; a full ring
/// defers uploads instead of blocking. Graphics thread only.
/// </summary>
internal sealed unsafe class GlStagingBuffer : IDisposable
{
    internal const int DefaultBytes = 32 * 1024 * 1024;
    private readonly GL _gl;
    private readonly uint _buffer;
    private readonly byte* _mapped;
    private readonly StagingRing _ring;
    private readonly List<nint> _completed = new();
    private readonly Func<nint, bool> _signaled;

    private GlStagingBuffer(GL gl, uint buffer, byte* mapped, int bytes)
    {
        _gl = gl; _buffer = buffer; _mapped = mapped; _ring = new(bytes);
        _signaled = fence =>
        {
            var state = _gl.ClientWaitSync(fence, (SyncObjectMask)0, 0);
            return state is GLEnum.AlreadySignaled or GLEnum.ConditionSatisfied;
        };
    }

    /// <summary>Null when buffer storage is unavailable or disabled with EDWINCRAFT_MESH_UPLOAD=subdata.</summary>
    internal static GlStagingBuffer? TryCreate(GL gl, int bytes = DefaultBytes)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("EDWINCRAFT_MESH_UPLOAD"), "subdata", StringComparison.OrdinalIgnoreCase))
            return null;
        int major = gl.GetInteger(GetPName.MajorVersion), minor = gl.GetInteger(GetPName.MinorVersion);
        if (major < 4 || major == 4 && minor < 4) return null;
        while (gl.GetError() != GLEnum.NoError) { }
        uint buffer = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.CopyReadBuffer, buffer);
        const BufferStorageMask storage = BufferStorageMask.MapWriteBit | BufferStorageMask.MapPersistentBit | BufferStorageMask.MapCoherentBit;
        gl.BufferStorage(BufferStorageTarget.CopyReadBuffer, (nuint)bytes, null, storage);
        void* mapped = gl.MapBufferRange(BufferTargetARB.CopyReadBuffer, 0, (nuint)bytes,
            MapBufferAccessMask.WriteBit | MapBufferAccessMask.PersistentBit | MapBufferAccessMask.CoherentBit);
        if (mapped == null || gl.GetError() != GLEnum.NoError)
        {
            gl.DeleteBuffer(buffer);
            return null;
        }
        return new(gl, buffer, (byte*)mapped, bytes);
    }

    internal int Capacity => _ring.Capacity;

    /// <summary>Frees ring space whose copies the GPU has finished. Call once per frame before uploading.</summary>
    internal void Reclaim()
    {
        _ring.Reclaim(_signaled, _completed);
        foreach (var fence in _completed) _gl.DeleteSync(fence);
        _completed.Clear();
    }

    /// <summary>Whether <paramref name="bytes"/> fit now, after freeing space of finished copies if needed.</summary>
    internal bool CanReserve(int bytes)
    {
        if (_ring.CanReserve(bytes)) return true;
        Reclaim();
        return _ring.CanReserve(bytes);
    }

    /// <summary>Reserves ring space; returns -1 while the GPU still reads every free byte.</summary>
    internal int TryReserve(int bytes)
    {
        int offset = _ring.TryReserve(bytes);
        if (offset >= 0) return offset;
        Reclaim();
        return _ring.TryReserve(bytes);
    }

    /// <summary>Copies CPU data into reserved ring memory (coherent: visible to later GL commands).</summary>
    internal void Write<T>(int offset, ReadOnlySpan<T> data) where T : unmanaged
    {
        var target = new Span<T>(_mapped + offset, data.Length);
        data.CopyTo(target);
    }

    /// <summary>Queues a GPU copy from ring memory into <paramref name="destination"/>.</summary>
    internal void CopyTo(uint destination, int sourceOffset, int destinationOffset, int bytes)
    {
        _gl.BindBuffer(BufferTargetARB.CopyReadBuffer, _buffer);
        _gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, destination);
        _gl.CopyBufferSubData(CopyBufferSubDataTarget.CopyReadBuffer, CopyBufferSubDataTarget.CopyWriteBuffer,
            sourceOffset, destinationOffset, (nuint)bytes);
    }

    /// <summary>Fences this frame's copies so their ring space returns once the GPU passes them.</summary>
    internal void EndFrame()
    {
        if (!_ring.HasUnfenced) return;
        _ring.Submit(_gl.FenceSync(SyncCondition.SyncGpuCommandsComplete, SyncBehaviorFlags.None));
    }

    public void Dispose()
    {
        foreach (var fence in _ring.Fences) _gl.DeleteSync(fence);
        _gl.BindBuffer(BufferTargetARB.CopyReadBuffer, _buffer);
        _gl.UnmapBuffer(BufferTargetARB.CopyReadBuffer);
        _gl.DeleteBuffer(_buffer);
    }
}
