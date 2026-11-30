namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>
/// Bounded idle GPU storage. All operations, including rejected returns and shutdown,
/// must run on the graphics thread. Checked-out meshes are owned by their caller.
/// </summary>
public sealed class GpuMeshPool : IDisposable
{
    private readonly Queue<(PooledMeshBuffer Buffer, ulong Bytes)> _buffers = new();
    public ulong BudgetBytes { get; private set; }
    private bool _disposed;
    public int Count => _buffers.Count;
    public bool IsEmpty => Count == 0;
    public ulong RetainedBytes { get; private set; }

    /// <summary>No idle retention until the graphics layer supplies a memory budget.</summary>
    public GpuMeshPool(ulong budgetBytes = 0) => BudgetBytes = budgetBytes;

    /// <summary>Retain at most one eighth of currently free GPU memory; unknown means no cache.</summary>
    public void UpdateAvailableMemory(ulong? availableBytes)
    {
        BudgetBytes = availableBytes.GetValueOrDefault() / 8;
        while (RetainedBytes > BudgetBytes && TryDequeue(out var buffer)) buffer.Mesh.Dispose();
    }

    public void Enqueue(PooledMeshBuffer buffer)
    {
        ulong bytes = buffer.Mesh.AllocatedBytes;
        if (_disposed || !buffer.Mesh.CanReuse || bytes == 0 || bytes > BudgetBytes - RetainedBytes)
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
