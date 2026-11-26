using System.Collections;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>
/// Keeps at most one reusable item per processor. Mesh jobs can return buffers
/// faster than the renderer consumes uploads; surplus buffers must not remain
/// rooted for the rest of the session.
/// </summary>
public sealed class BoundedConcurrentPool<T> : IReadOnlyCollection<T>
{
    private readonly Queue<T> _queue = new();
    private readonly object _gate = new();
    private readonly int _limit;

    public BoundedConcurrentPool(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        _limit = limit;
    }

    public int Count { get { lock (_gate) return _queue.Count; } }
    public bool IsEmpty { get { lock (_gate) return _queue.Count == 0; } }

    public void Enqueue(T item)
    {
        lock (_gate)
        {
            if (_queue.Count < _limit) _queue.Enqueue(item);
        }
    }

    public bool TryDequeue(out T item)
    {
        lock (_gate) return _queue.TryDequeue(out item!);
    }

    public IEnumerator<T> GetEnumerator()
    {
        lock (_gate) return ((IEnumerable<T>)_queue.ToArray()).GetEnumerator();
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
