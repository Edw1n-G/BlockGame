namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>
/// Bounded idle GPU storage. All operations, including rejected returns and shutdown,
/// must run on the graphics thread. Checked-out meshes are owned by their caller.
/// </summary>
public sealed class GpuMeshPool : IDisposable
{
    public const int DefaultMaxCount = 64;
    public const ulong DefaultMaxBytes = 64UL * 1024 * 1024;
    private readonly Queue<(PooledMeshBuffer Buffer, ulong Bytes)> _buffers = new();
    private readonly int _maxCount;
    private readonly ulong _maxBytes;
    private bool _disposed;
    public int Count => _buffers.Count;
    public bool IsEmpty => Count == 0;
    public ulong RetainedBytes { get; private set; }

    public GpuMeshPool(int maxCount = DefaultMaxCount, ulong maxBytes = DefaultMaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxCount);
        _maxCount = maxCount;
        _maxBytes = maxBytes;
    }

    public void Enqueue(PooledMeshBuffer buffer)
    {
        ulong bytes = buffer.Mesh.AllocatedBytes;
        if (_disposed || !buffer.Mesh.CanReuse || Count >= _maxCount || bytes > _maxBytes - RetainedBytes)
        {
            buffer.Mesh.Dispose();
            return;
        }
        _buffers.Enqueue((buffer, bytes));
        RetainedBytes += bytes;
    }

    public bool TryDequeue(out PooledMeshBuffer buffer)
    {
        if (!_buffers.TryDequeue(out var entry)) { buffer = default; return false; }
        RetainedBytes -= entry.Bytes;
        buffer = entry.Buffer;
        return true;
    }

    public void Dispose()
    {
        _disposed = true;
        while (TryDequeue(out var buffer)) buffer.Mesh.Dispose();
    }
}
