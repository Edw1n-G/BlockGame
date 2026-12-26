namespace EdwinCraft.Core.Common;

/// <summary>What is free of a row of equal units, for handing out pieces of it. Pieces that become free join their neighbors at once.</summary>
public sealed class FreeRanges
{
    // Ranges never touch each other: by length, and by their first unit and the unit after them.
    private readonly SortedSet<(int Length, int First)> _byLength = [];
    private readonly Dictionary<int, int> _lengths = [], _firsts = [];

    /// <summary>Free units.</summary>
    public int Count { get; private set; }

    public FreeRanges(int units) => Add(0, units);

    /// <summary>The most units in one piece.</summary>
    public int Longest => _byLength.Count > 0 ? _byLength.Max.Length : 0;

    /// <summary>Whether the longest ranges, at most <paramref name="pieces"/> of them, hold that many units.</summary>
    public bool Fits(int units, int pieces)
    {
        if (Count < units) return false;
        foreach (var (length, _) in _byLength.Reverse())
        {
            if ((units -= length) <= 0) return true;
            if (--pieces == 0) return false;
        }
        return false;
    }

    /// <summary>
    /// Takes that many units in one piece, from the shortest range that holds them; -1 without one. The piece starts at a
    /// multiple of <paramref name="step"/>.
    /// </summary>
    public int Take(int units, int step = 1)
    {
        if (Longest < units) return -1;
        foreach (var (length, first) in _byLength.GetViewBetween((units, 0), (int.MaxValue, 0)))
        {
            int start = (first + step - 1) / step * step;
            if (start + units > first + length) continue;
            Remove(first, length);
            if (start > first) Add(first, start - first);
            if (first + length > start + units) Add(start + units, first + length - start - units);
            return start;
        }
        return -1;
    }

    /// <summary>Makes units free again.</summary>
    public void Give(int first, int units)
    {
        if (_firsts.TryGetValue(first, out int before))
        {
            Remove(before, first - before);
            (first, units) = (before, units + first - before);
        }
        if (_lengths.TryGetValue(first + units, out int after))
        {
            Remove(first + units, after);
            units += after;
        }
        Add(first, units);
    }

    private void Add(int first, int length)
    {
        _byLength.Add((length, first));
        _lengths.Add(first, length);
        _firsts.Add(first + length, first);
        Count += length;
    }

    private void Remove(int first, int length)
    {
        _byLength.Remove((length, first));
        _lengths.Remove(first);
        _firsts.Remove(first + length);
        Count -= length;
    }
}
