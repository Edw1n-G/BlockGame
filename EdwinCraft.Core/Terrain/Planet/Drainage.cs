namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// The way of the water and what it does to the ground. Every point of the land drains to one neighbour until the sea;
/// hollows fill up to where they spill over ("priority flood"), and rivers cut into the rising land by the water they carry.
/// </summary>
internal sealed class Drainage
{
    /// <summary>What a lake or a plain rises per point, so that water always knows its way out.</summary>
    private const float Tilt = 0.0008f;
    /// <summary>Discharge counts the rain of this many square blocks as 1.</summary>
    private const float Catchment = 10_000;
    private const float SteepestSlope = 1.1f;

    private readonly PlanetGrid _grid;
    private readonly bool[] _sea, _seen;
    private readonly float[] _seaLevel;
    private readonly PointHeap _heap;
    private readonly int[] _order;
    private float[] _smoothed;
    private int _land;

    /// <param name="seaLevel">The height of the water at the points of the seas; null where all lie at 0.</param>
    public Drainage(PlanetGrid grid, bool[] sea, float[] height, float[]? seaLevel = null)
    {
        (_grid, _sea, Height) = (grid, sea, height);
        _seaLevel = seaLevel ?? new float[grid.Count];
        _seen = new bool[grid.Count];
        _heap = new PointHeap(grid.Count);
        _order = new int[grid.Count];
        _smoothed = new float[grid.Count];
        Level = new float[grid.Count];
        Discharge = new float[grid.Count];
        Down = new int[grid.Count];
    }

    /// <summary>The ground. Replaced while eroding, so read it again after <see cref="Erode"/>.</summary>
    public float[] Height { get; private set; }
    /// <summary>The surface of the water if every hollow were full; the ground where there is none.</summary>
    public float[] Level { get; }
    /// <summary>The water that comes through each point.</summary>
    public float[] Discharge { get; }
    /// <summary>The neighbour each point drains to; itself in the sea.</summary>
    public int[] Down { get; }
    /// <summary>All land from the coast upwards: a point comes after the one it drains to.</summary>
    public ReadOnlySpan<int> Order => _order.AsSpan(0, _land);

    /// <summary>Finds the way of the water over the ground as it is.</summary>
    public void Route()
    {
        Array.Clear(_seen);
        _land = 0;
        for (int p = 0; p < _grid.Count; p++)
            if (_sea[p]) (_seen[p], Level[p], Down[p]) = (true, _seaLevel[p], p);
        for (int p = 0; p < _grid.Count; p++)
            if (_sea[p]) Reach(p, _seaLevel[p] + 0.001f);
        while (_heap.Count > 0)
        {
            int point = _heap.Pop();
            _order[_land++] = point;
            Reach(point, Level[point] + Tilt);
        }
        // Down the steepest way. The level always falls that way, so there are no circles.
        _grid.ForEach(p =>
        {
            if (_sea[p]) return;
            float steepest = 0;
            for (int d = 0; d < 8; d++)
            {
                int next = _grid.Next(p, d);
                float slope = (Level[p] - Level[next]) / _grid.Step(d);
                if (slope > steepest) (steepest, Down[p]) = (slope, next);
            }
        });
    }

    private void Reach(int from, float atLeast)
    {
        for (int d = 0; d < 8; d++)
        {
            int next = _grid.Next(from, d);
            if (_seen[next]) continue;
            (_seen[next], Down[next], Level[next]) = (true, from, MathF.Max(Height[next], atLeast));
            _heap.Push(Level[next], next);
        }
    }

    /// <summary>Lets the rain run down; null for the same rain everywhere. Needs <see cref="Route"/>.</summary>
    public void Collect(float[]? rain)
    {
        float each = _grid.Spacing * _grid.Spacing / Catchment;
        Array.Clear(Discharge);
        for (int i = _land - 1; i >= 0; i--)
        {
            int point = _order[i], down = Down[point];
            Discharge[point] += rain == null ? each : each * rain[point];
            if (!_sea[down]) Discharge[down] += Discharge[point];
        }
    }

    /// <summary>One step of rising land and cutting rivers. Solved from the coast upwards, so that large steps stay stable.</summary>
    public void Erode(float time, float[] uplift, float[]? rain)
    {
        Route();
        Collect(rain);
        for (int i = 0; i < _land; i++)
        {
            int point = _order[i], down = Down[point];
            bool diagonal = _grid.Column(point) != _grid.Column(down) && _grid.Row(point) != _grid.Row(down);
            float step = _grid.Step(diagonal ? 1 : 0), below = _sea[down] ? _seaLevel[down] : Height[down];
            float height = Height[point] + time * 3 * uplift[point];
            if (height > below)
            {
                float cut = 8.4f * time * MathF.Sqrt(Discharge[point]) / step;
                height = MathF.Min((height + cut * below) / (1 + cut), below + step * SteepestSlope);
            }
            Height[point] = height;
        }
        Smooth(0.12f * time * 256 / (_grid.Spacing * _grid.Spacing));
    }

    // Soil creeps downhill, which rounds the ridges.
    private void Smooth(float strength)
    {
        strength = MathF.Min(strength, 0.2f);
        float[] from = Height, to = _smoothed;
        _grid.ForEach(p =>
        {
            float sum = 0;
            if (!_sea[p])
                for (int d = 0; d < 8; d += 2)
                {
                    int next = _grid.Next(p, d);
                    sum += (_sea[next] ? _seaLevel[next] : from[next]) - from[p];
                }
            to[p] = from[p] + strength * sum;
        });
        (Height, _smoothed) = (to, from);
    }
}
