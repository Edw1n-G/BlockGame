namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>Points in the order of a value, the smallest first. Holds each point of the grid once at most, so it never grows.</summary>
internal sealed class PointHeap(int capacity)
{
    // A binary heap; the first place stays empty, so the parent of i is i / 2.
    private readonly float[] _values = new float[capacity + 1];
    private readonly int[] _points = new int[capacity + 1];

    public int Count { get; private set; }

    public void Push(float value, int point)
    {
        int at = ++Count;
        for (; at > 1 && _values[at >> 1] > value; at >>= 1) (_values[at], _points[at]) = (_values[at >> 1], _points[at >> 1]);
        (_values[at], _points[at]) = (value, point);
    }

    public int Pop()
    {
        int first = _points[1];
        float value = _values[Count];
        int point = _points[Count--], at = 1;
        for (int child; (child = at * 2) <= Count; at = child)
        {
            if (child < Count && _values[child + 1] < _values[child]) child++;
            if (_values[child] >= value) break;
            (_values[at], _points[at]) = (_values[child], _points[child]);
        }
        (_values[at], _points[at]) = (value, point);
        return first;
    }
}
