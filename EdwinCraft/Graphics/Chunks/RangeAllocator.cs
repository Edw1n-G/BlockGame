namespace EdwinCraft.Graphics.Chunks;

/// <summary>Hands out short index ranges of a growing table and reuses freed ranges of the same length.</summary>
internal sealed class RangeAllocator
{
    private readonly Dictionary<int, Stack<int>> _free = new();
    /// <summary>End of the used part of the table.</summary>
    internal int End { get; private set; }

    internal int Allocate(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        if (_free.TryGetValue(length, out var ranges) && ranges.TryPop(out int start)) return start;
        start = End;
        End = checked(End + length);
        return start;
    }

    internal void Free(int start, int length)
    {
        if (!_free.TryGetValue(length, out var ranges)) _free.Add(length, ranges = new());
        ranges.Push(start);
    }

    internal void Clear() { _free.Clear(); End = 0; }
}
