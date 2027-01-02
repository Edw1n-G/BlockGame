using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// The map of a whole planet, one point per 16 blocks: ground, water, climate, magic, and what people have built. Made once
/// for a world by <see cref="PlanetBuilder"/> and kept in its folder (<see cref="PlanetFile"/>), so everything in the
/// world can ask what lies far away. Cannot change, so every thread may read it.
/// It holds local values, not biomes: what grows and lives at a place follows from what each species likes.
/// </summary>
public sealed class PlanetAtlas
{
    /// <summary>Water deeper than this in a hollow is a lake.</summary>
    public const float LakeDepth = 1.5f;
    /// <summary>From this <see cref="Discharge"/> on, water is a river.</summary>
    public const float RiverDischarge = 45;
    /// <summary>Where the clouds hang. The highest mountains stand above them.</summary>
    public const float CloudHeight = 240;

    /// <summary>
    /// So many blocks the lands between the two rims lie above those on both sides, water and all. A step of 96, because
    /// seas must stand on multiples of 8 (<see cref="SeaSteps"/>) and ores lie in chunks of 16.
    /// </summary>
    public const int MiddleLift = 96;

    // Without the lift.
    private readonly float[] _height, _level, _temperature, _rain, _moisture, _magic, _discharge;
    private readonly byte[] _down;
    // Per point whether it is lifted, and whether a rim is so near that columns around it must ask.
    private readonly bool[] _lifted, _nearStep;
    private readonly Lazy<PlanetRelief> _relief;
    private readonly Lazy<Deep.DeepMap?> _deep;
    private readonly Lazy<bool[]> _broad;
    // From this part of the planet on a lake looks like a sea.
    internal const float LeastBroad = 0.0012f;

    internal PlanetAtlas(PlanetGrid grid, int seed, PlanetFields fields, IReadOnlyList<PlanetPlace> places, IReadOnlyList<PlanetRoad> roads, int? start, IReadOnlyList<float[]?>? rims = null)
    {
        (Grid, Seed, Places, Roads, Start) = (grid, seed, places, roads, start);
        (_height, _level, _temperature, _rain, _moisture, _magic, _discharge, _down) =
            (fields.Height, fields.Level, fields.Temperature, fields.Rain, fields.Moisture, fields.Magic, fields.Discharge, fields.Down);
        if (start is { } middle && rims is [var first, var second])
            (StartRim, FarRim) = (Line(RimShape.Start, first), Line(RimShape.Far, second));
        (_lifted, _nearStep) = (new bool[grid.Count], new bool[grid.Count]);
        if (StartRim != null || FarRim != null)
            grid.ForEach(p =>
            {
                var (x, z) = grid.Block(p);
                float fromStart = StartRim?.Across(x, z) ?? float.MaxValue, fromFar = FarRim?.Across(x, z) ?? -float.MaxValue;
                _lifted[p] = fromStart > 0 && fromFar <= 0;
                float near = 2 * grid.Spacing + RimLine.StepHalf;
                _nearStep[p] = MathF.Abs(fromStart) < near || MathF.Abs(fromFar) < near || FarRim?.Ramp(x, z, 2 * grid.Spacing) != null;
            });
        Islands = new PlanetIslands(this);
        _relief = new(() => new PlanetRelief(this));
        _deep = new(() => Planet.Deep.DeepMap.Of(this));
        _broad = new(Broad);

        RimLine? Line(RimShape shape, float[]? radii) => radii == null ? null : new(grid, shape, start!.Value, radii, places);
    }

    public PlanetGrid Grid { get; }
    public int Seed { get; }
    public IReadOnlyList<PlanetPlace> Places { get; }
    public IReadOnlyList<PlanetRoad> Roads { get; }
    /// <summary>The point where new players start; null on a planet without a village.</summary>
    public int? Start { get; }

    /// <summary>The cliffs that close the easy land around the start, and those between the middle lands and the far, dark ones; null on a planet without.</summary>
    internal RimLine? StartRim { get; }
    internal RimLine? FarRim { get; }

    /// <summary>What floats above the ground.</summary>
    internal PlanetIslands Islands { get; }
    /// <summary>Plateaus, gorges and needles, which the heights here know nothing of. Worked out when someone first asks.</summary>
    internal PlanetRelief Relief => _relief.Value;

    /// <summary>The world far below; null on a planet without one.</summary>
    internal Deep.DeepMap? Deep => _deep.Value;

    /// <summary>The ground at a block, below 0 under the sea.</summary>
    public float Height(float x, float z) => Unlifted(x, z) + LiftAt(x, z);
    /// <summary>The same as if the middle lands were not lifted: what all shapes of the land are worked out on.</summary>
    internal float Unlifted(float x, float z) => Grid.Sample(_height, x, z);
    internal float UnliftedAt(int point) => _height[point];

    /// <summary>How far the ground at a block is lifted: <see cref="MiddleLift"/> in the middle lands, with a step inside the rock of the rims and a ramp in every gate.</summary>
    internal float LiftAt(float x, float z)
    {
        int point = Grid.PointAt(x, z);
        if (!_nearStep[point]) return _lifted[point] ? MiddleLift : 0;
        float part = StartRim == null ? 1 : Step(StartRim.Across(x, z));
        if (FarRim != null)
        {
            part = MathF.Min(part, 1 - Step(FarRim.Across(x, z)));
            if (FarRim.Ramp(x, z, 0) is var (level, inside)) part = float.Lerp(MathF.Max(part, level), level, inside);
        }
        return part * MiddleLift;

        static float Step(float across)
        {
            float t = Math.Clamp(across / (2 * RimLine.StepHalf) + 0.5f, 0, 1);
            return t * t * (3 - 2 * t);
        }
    }

    /// <summary>Whether a point belongs to the lifted middle lands.</summary>
    public bool IsLifted(int point) => _lifted[point];
    private float Lifted(float[] values, int point) => values[point] + (_lifted[point] ? MiddleLift : 0);

    /// <summary>How deep the sea or a lake is at a block; 0 on land.</summary>
    internal float WaterDepth(float x, float z)
    {
        float column = (x + Grid.Period / 2f) / Grid.Spacing - 0.5f, row = (z + Grid.Period / 2f) / Grid.Spacing - 0.5f;
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        float right = column - left, down = row - top;
        return float.Lerp(float.Lerp(At(0, 0), At(1, 0), right), float.Lerp(At(0, 1), At(1, 1), right), down);

        float At(int columns, int rows) => Grid.At(left + columns, top + rows) is var p && (IsSea(p) || IsLake(p)) ? MathF.Max(0, _level[p] - _height[p]) : 0;
    }

    /// <summary>Degrees Celsius at the ground.</summary>
    public float Temperature(float x, float z) => Grid.Sample(_temperature, x, z);
    /// <summary>Rain; 1 is about the mean over all land.</summary>
    public float Rain(float x, float z) => Grid.Sample(_rain, x, z);
    /// <summary>The water plants find: rain, and more beside rivers and lakes.</summary>
    public float Moisture(float x, float z) => Grid.Sample(_moisture, x, z);
    /// <summary>The magic in the ground, 0..1.</summary>
    public float Magic(float x, float z) => Grid.Sample(_magic, x, z);

    public float HeightAt(int point) => Lifted(_height, point);
    public float TemperatureAt(int point) => _temperature[point];
    public float RainAt(int point) => _rain[point];
    public float MoistureAt(int point) => _moisture[point];
    public float MagicAt(int point) => _magic[point];
    /// <summary>The surface of the water at a lake or river, and the ground elsewhere; 0 on the sea.</summary>
    public float LevelAt(int point) => Lifted(_level, point);
    /// <summary>The water that runs through a point: 1 is the mean rain of 10,000 square blocks.</summary>
    public float Discharge(int point) => _discharge[point];

    /// <summary>The ocean at height 0. Where it reaches into the middle lands, it stands higher and counts as a lake.</summary>
    public bool IsSea(int point) => IsEnd(point) && !_lifted[point];
    /// <summary>Whether water that comes here runs no further.</summary>
    public bool IsEnd(int point) => _down[point] == PlanetFields.NoWay;
    public bool IsLake(int point) => !IsSea(point) && _level[point] - _height[point] > LakeDepth;
    /// <summary>Whether a point lies in the ocean or in one of the seas above it, which are lakes as far as their water goes.</summary>
    public bool IsBroad(int point) => IsSea(point) || _broad.Value[point];
    public bool IsRiver(int point) => !IsEnd(point) && _discharge[point] > RiverDischarge;

    private bool[] Broad()
    {
        var broad = new bool[Grid.Count];
        var seen = new bool[Grid.Count];
        var lake = new List<int>();
        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start] || !IsLake(start)) continue;
            lake.Clear();
            lake.Add(start);
            seen[start] = true;
            for (int i = 0; i < lake.Count; i++)
                for (int d = 0; d < 8; d++)
                {
                    int next = Grid.Next(lake[i], d);
                    if (seen[next] || !IsLake(next)) continue;
                    seen[next] = true;
                    lake.Add(next);
                }
            if (lake.Count >= LeastBroad * Grid.Count) foreach (int point in lake) broad[point] = true;
        }
        return broad;
    }

    /// <summary>The neighbour the water of a point runs to; the point itself where it ends (<see cref="IsEnd"/>), as every way does at last.</summary>
    public int Downstream(int point) => IsEnd(point) ? point : Grid.Next(point, _down[point]);

    /// <summary>The steepest slope from a point to a neighbour, without the step at a rim.</summary>
    public float SlopeAt(int point) => SlopeOf(Grid, _height, point);

    internal static float SlopeOf(PlanetGrid grid, float[] height, int point)
    {
        float steepest = 0, here = MathF.Max(0, height[point]);
        for (int d = 0; d < 8; d++) steepest = MathF.Max(steepest, MathF.Abs(here - MathF.Max(0, height[grid.Next(point, d)])) / grid.Step(d));
        return steepest;
    }

    /// <summary>
    /// How the water of a lake or river moves at a point, in blocks per second along X and Z: towards the outlet of a lake,
    /// down a river, slower where it is wide and deep. Zero on the ocean, lifted or not, and on land.
    /// </summary>
    public Vector2 Flow(int point)
    {
        bool lake = IsLake(point);
        if (IsEnd(point) || !lake && !IsRiver(point)) return Vector2.Zero;
        // The way of a single point is one of eight directions; with the water around it, a smooth one.
        var sum = Vector2.Zero;
        for (int row = -2; row <= 2; row++)
        for (int column = -2; column <= 2; column++)
        {
            int near = Grid.Offset(point, column, row);
            if (IsEnd(near) || !IsLake(near) && !IsRiver(near)) continue;
            var (x, z) = Grid.Way(near, Downstream(near));
            sum += Vector2.Normalize(new Vector2(x, z)) * MathF.Log2(2 + _discharge[near]) / (1 + column * column + row * row);
        }
        if (sum.LengthSquared() < 1e-6f) return Vector2.Zero;
        int down = Downstream(point);
        float speed = lake
            ? 0.05f + 0.45f * MathF.Min(1, _discharge[point] / (60 * (_level[point] - _height[point])))
            : Math.Clamp(0.6f + 6 * MathF.Sqrt(MathF.Max(0, _level[point] - _level[down]) / Grid.Distance(point, down)), 0.6f, 3);
        return Vector2.Normalize(sum) * speed;
    }
}

/// <summary>The values of all points while a planet is made, saved or read.</summary>
internal sealed record PlanetFields(float[] Height, float[] Level, float[] Temperature, float[] Rain, float[] Moisture, float[] Magic, float[] Discharge, byte[] Down)
{
    /// <summary>In <see cref="Down"/>: the sea, which drains nowhere. Smaller numbers are directions of the grid.</summary>
    public const byte NoWay = 8;
}
