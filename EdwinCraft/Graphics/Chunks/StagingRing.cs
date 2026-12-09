namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// Space bookkeeping for a fenced ring of upload memory, without graphics API calls.
/// Positions grow monotonically; offsets are positions modulo the capacity. A reservation never wraps:
/// the tail of the ring is skipped instead, so each reservation is one contiguous range.
/// </summary>
internal sealed class StagingRing
{
    internal const int Alignment = 16;
    private readonly Queue<(nint Fence, long End)> _pending = new();
    private long _write, _read, _fenced;

    internal StagingRing(int capacity)
    {
        if (capacity <= 0 || capacity % Alignment != 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
    }

    internal int Capacity { get; }
    /// <summary>Bytes written or still in use by the GPU, including skipped ring tails.</summary>
    internal long InUse => _write - _read;
    internal int PendingFences => _pending.Count;
    /// <summary>Whether bytes were reserved since the last <see cref="Submit"/>.</summary>
    internal bool HasUnfenced => _write != _fenced;

    /// <summary>Whether <see cref="TryReserve"/> would succeed now.</summary>
    internal bool CanReserve(int bytes)
    {
        if (bytes <= 0 || bytes > Capacity) throw new ArgumentOutOfRangeException(nameof(bytes));
        int size = (bytes + Alignment - 1) & ~(Alignment - 1);
        int offset = (int)(_write % Capacity);
        long skip = offset + size > Capacity ? Capacity - offset : 0;
        return _write + skip + size - _read <= Capacity;
    }

    /// <summary>Reserves <paramref name="bytes"/> contiguous bytes; returns the offset, or -1 while the GPU still reads the space.</summary>
    internal int TryReserve(int bytes)
    {
        if (!CanReserve(bytes)) return -1;
        int size = (bytes + Alignment - 1) & ~(Alignment - 1);
        int offset = (int)(_write % Capacity);
        long skip = offset + size > Capacity ? Capacity - offset : 0;
        _write += skip;
        offset = (int)(_write % Capacity);
        _write += size;
        return offset;
    }

    /// <summary>Guards everything reserved since the previous call with <paramref name="fence"/>.</summary>
    internal void Submit(nint fence)
    {
        _pending.Enqueue((fence, _write));
        _fenced = _write;
    }

    /// <summary>Releases space of completed fences in submission order; returns the fences to delete.</summary>
    internal void Reclaim(Func<nint, bool> signaled, List<nint> completed)
    {
        while (_pending.TryPeek(out var head) && signaled(head.Fence))
        {
            _pending.Dequeue();
            _read = head.End;
            completed.Add(head.Fence);
        }
    }

    internal IEnumerable<nint> Fences => _pending.Select(p => p.Fence);
}
