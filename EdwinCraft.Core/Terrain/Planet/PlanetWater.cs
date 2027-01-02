using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// The rivers and lakes of a planet as blocks need them. The map knows only which points 16 blocks apart they pass; here
/// rivers become winding channels as wide as the water they carry, and lakes get a shore. Water is made of whole blocks,
/// so a river falls one block at a time, and its banks are always a little higher than its water. Thread safe.
/// </summary>
internal sealed class PlanetWater
{
    /// <summary>No water in a column (besides the sea and flooded caves).</summary>
    public const int None = int.MinValue;

    // Half the width and the depth of a river grow with the root of its water.
    private const float NarrowRadius = 1.6f, RadiusPerRoot = 0.21f, ShallowDepth = 1.2f, DepthPerRoot = 0.05f;
    /// <summary>How high the ground beside water lies above it: one block, after rounding.</summary>
    private const float Freeboard = 0.6f;
    /// <summary>From the water's edge the ground returns to its own height over this many blocks; wide rivers have wide valleys.</summary>
    private const float BankWidth = 12;
    /// <summary>So near to the water nothing but the bank decides the height, so that no gap opens in it.</summary>
    private const float FirmBank = 2, NoRockWithin = 5;
    /// <summary>A lake must be so much deeper than its shore at a point to count there.</summary>
    private const float ShallowLake = 0.3f;
    private const float ShoreNoise = 0.16f;
    /// <summary>About how many blocks a lake's shore lies from where it counts nothing any more.</summary>
    private const float ShoreWidth = 32;
    /// <summary>A river beside a lake of its height joins it where the land between them is narrower than half of this.</summary>
    private const float Joining = 40;
    private const int ShoreLength = 32;

    private readonly PlanetAtlas _atlas;
    private readonly PlanetStrips _rivers;
    // Per point the lake it belongs to, from 1; 0 for none.
    private readonly ushort[] _lake;
    private readonly int[] _lakeLevel;

    public PlanetWater(PlanetAtlas atlas)
    {
        _atlas = atlas;
        (_lake, _lakeLevel) = Lakes(atlas);
        _rivers = new PlanetStrips(atlas.Grid, Rivers(), half => 2 * half + BankWidth);
    }

    private static (ushort[], int[]) Lakes(PlanetAtlas atlas)
    {
        var grid = atlas.Grid;
        var lake = new ushort[grid.Count];
        var levels = new List<int> { None };
        var front = new Queue<int>();
        for (int start = 0; start < grid.Count; start++)
        {
            if (lake[start] != 0 || !atlas.IsLake(start) || levels.Count > ushort.MaxValue) continue;
            float level = atlas.LevelAt(start);
            ushort number = (ushort)levels.Count;
            lake[start] = number;
            front.Enqueue(start);
            while (front.TryDequeue(out int point))
            {
                level = MathF.Min(level, atlas.LevelAt(point));
                for (int d = 0; d < 8; d++)
                {
                    int next = grid.Next(point, d);
                    if (lake[next] != 0 || atlas.IsSea(next) || atlas.LevelAt(next) - atlas.HeightAt(next) < ShallowLake
                        || MathF.Abs(atlas.LevelAt(next) - atlas.LevelAt(point)) > 1) continue;
                    lake[next] = number;
                    front.Enqueue(next);
                }
            }
            levels.Add(Math.Max(1, (int)MathF.Floor(level + 0.01f)));
        }
        return (lake, [.. levels]);
    }

    private IEnumerable<Strip> Rivers()
    {
        var grid = _atlas.Grid;
        bool IsStream(int point) => _atlas.IsRiver(point) || !_atlas.IsEnd(point) && _lake[point] != 0 && _atlas.Discharge(point) > PlanetAtlas.RiverDischarge;
        var levels = Levels(IsStream);
        for (int point = 0; point < grid.Count; point++)
        {
            if (!IsStream(point)) continue;
            int down = _atlas.Downstream(point);
            var here = Vector2.Zero;
            var after = Way(point, down) / 2;
            bool spring = true;
            for (int d = 0; d < 8; d++)
            {
                int above = grid.Next(point, d);
                if (!IsStream(above) || _atlas.Downstream(above) != point) continue;
                spring = false;
                // From half way above to half way below, bent at the point itself.
                foreach (var piece in Bend(point, Way(point, above) / 2, here, after, (levels[above] + levels[point]) / 2, (levels[point] + levels[down]) / 2,
                    _atlas.Discharge(above), _atlas.Discharge(point))) yield return piece;
            }
            if (spring)
                foreach (var piece in Bend(point, here, after / 2, after, levels[point], (levels[point] + levels[down]) / 2, _atlas.Discharge(point) / 4, _atlas.Discharge(point)))
                    yield return piece;
            if (_atlas.IsEnd(down))
                foreach (var piece in Bend(point, after, after * 1.5f, after * 2, (levels[point] + levels[down]) / 2, levels[down], _atlas.Discharge(point), _atlas.Discharge(point)))
                    yield return piece;
        }
    }

    private Vector2 Way(int from, int to) => PlanetStrips.Way(_atlas.Grid, from, to);

    private IEnumerable<Strip> Bend(int point, Vector2 a, Vector2 b, Vector2 c, float levelA, float levelC, float waterA, float waterC)
    {
        // Through a lake there is no channel.
        if (_lake[point] != 0 && levelA == levelC && levelA == _lakeLevel[_lake[point]]) yield break;
        foreach (var strip in PlanetStrips.Bend(_atlas.Grid, _atlas.Seed, point, a, b, c, levelA, levelC, Radius(MathF.Sqrt(waterA)), Radius(MathF.Sqrt(waterC)))) yield return strip;
    }

    // The map rounds its levels; water must never have to run up.
    private float[] Levels(Func<int, bool> isStream)
    {
        var grid = _atlas.Grid;
        var levels = new float[grid.Count];
        var front = new Queue<int>();
        for (int point = 0; point < grid.Count; point++)
        {
            if (_atlas.IsEnd(point)) levels[point] = _atlas.LevelAt(point);
            if (!isStream(point)) continue;
            int down = _atlas.Downstream(point);
            if (isStream(down)) continue;
            levels[point] = OwnLevel(point);
            front.Enqueue(point);
        }
        while (front.TryDequeue(out int point))
            for (int d = 0; d < 8; d++)
            {
                int above = grid.Next(point, d);
                if (!isStream(above) || _atlas.Downstream(above) != point) continue;
                levels[above] = _lake[above] != 0 ? MathF.Max(OwnLevel(above), 0) : _atlas.IsLifted(above) != _atlas.IsLifted(point) ? OwnLevel(above) // Inside a rim, which hides the step.
                    : MathF.Max(OwnLevel(above), levels[point]);
                front.Enqueue(above);
            }
        return levels;

        float OwnLevel(int point) => _lake[point] is var lake and not 0 ? _lakeLevel[lake] : MathF.Max(0, _atlas.LevelAt(point));
    }

    private static float Radius(float root) => NarrowRadius + RadiusPerRoot * root;

    /// <summary>Whether a column may be water or bank; the others need no further question.</summary>
    public bool IsNear(float x, float z)
    {
        if (!_rivers.Near(x, z).IsEmpty) return true;
        int point = _atlas.Grid.PointAt(x, z);
        for (int row = -2; row <= 2; row++)
        for (int column = -2; column <= 2; column++)
            if (_lake[_atlas.Grid.Offset(point, column, row)] != 0) return true;
        return false;
    }

    /// <summary>
    /// Digs beds and raises banks: changes the height of the ground at a column and how much rock may move it, and returns
    /// the height up to which water stands there, or <see cref="None"/>.
    /// </summary>
    public int Shape(float x, float z, ref float height, ref float rock) => Shape(x, z, ref height, ref rock, out _);

    /// <param name="beside">The height of the water next to the column where it has none itself, or <see cref="None"/>.</param>
    public int Shape(float x, float z, ref float height, ref float rock, out int beside)
    {
        beside = None;
        int water = None;
        float own = height, firm = float.MinValue;
        var (lake, inside) = LakeAt(x, z);
        if (lake != 0)
        {
            int level = beside = _lakeLevel[lake];
            rock *= Math.Clamp(1 - inside * 3, 0, 1);
            if (inside >= 0.5f)
            {
                height = MathF.Min(height, level - Freeboard - (inside - 0.5f) * 3);
                return level;
            }
            // The rim, falling off outwards where the land around is lower.
            firm = level + Freeboard - MathF.Max(0, 0.4f - inside) * 8;
        }

        float nearest = float.MaxValue, radius = 0;
        int nearestLevel = 0;
        float depth = 0, into = 0;
        foreach (int i in _rivers.Near(x, z))
        {
            var strip = _rivers[i];
            float distance = _rivers.Distance(strip, x, z, out float along), r = strip.Half(along), edge = distance - r;
            int level = (int)MathF.Floor(strip.Level(along) + 0.01f);
            if (edge < 0)
            {
                // Where two meet, the lower one takes the water.
                if (water == None || level < water) water = level;
                if (level > water) continue;
                (depth, into) = (MathF.Max(depth, ShallowDepth + DepthPerRoot * (r - NarrowRadius) / RadiusPerRoot), MathF.Max(into, 1 - distance * distance / (r * r)));
            }
            else if (edge < FirmBank && level > 0) firm = MathF.Max(firm, level + Freeboard);
            if (edge < nearest) (nearest, nearestLevel, radius) = (edge, level, r);
        }
        if (lake != 0 && water == None && Together(inside, nearest) is < FirmBank and var edgeOfBoth && nearestLevel <= _lakeLevel[lake])
        {
            int level = _lakeLevel[lake];
            if (edgeOfBoth < 0 && nearestLevel == level)
            {
                height = MathF.Min(height, level - Freeboard - MathF.Min(1.2f, -edgeOfBoth * 0.4f));
                rock = 0;
                return level;
            }
            firm = MathF.Max(firm, level + Freeboard);
        }
        if (water != None)
        {
            height = water - Freeboard - depth * into;
            rock = 0;
            // In the sea and in deep hollows the ground may already lie lower.
            if (water == 0) height = MathF.Min(height, own);
            return water;
        }
        if (nearest < BankWidth + radius)
        {
            beside = Math.Max(beside, nearestLevel);
            float back = nearest / (BankWidth + radius);
            back = back * back * (3 - 2 * back);
            float bank = nearestLevel + Freeboard + 0.05f * nearest;
            // At the height of the sea nothing has to be kept from running out.
            if (nearestLevel > 0 || own > bank) height = bank + (own - bank) * back;
            rock *= nearest < NoRockWithin ? 0 : back;
        }
        height = MathF.Max(height, firm);
        return None;
    }

    // The distance to the common edge of a lake and a river beside it, both rounded towards each other.
    private static float Together(float inside, float river)
    {
        float shore = (0.5f - inside) * ShoreWidth, both = MathF.Max(0, Joining - MathF.Abs(shore - river));
        return MathF.Min(shore, river) - both * both / (4 * Joining);
    }

    /// <summary>Whether water would be seen at a column from far away, where a river is drawn <paramref name="wider"/> blocks wider to each side.</summary>
    public bool Shows(float x, float z, float wider)
    {
        var (lake, inside) = LakeAt(x, z);
        if (inside >= 0.5f) return true;
        foreach (int i in _rivers.Near(x, z))
        {
            var strip = _rivers[i];
            float edge = _rivers.Distance(strip, x, z, out float along) - strip.Half(along);
            if (edge < wider || lake != 0 && Together(inside, edge) < 0
                && (int)MathF.Floor(strip.Level(along) + 0.01f) == _lakeLevel[lake]) return true;
        }
        return false;
    }

    // The lake around a column and how far inside it lies: 0.5 at the shore, 1 well inside.
    private (ushort Lake, float Inside) LakeAt(float x, float z)
    {
        var grid = _atlas.Grid;
        float column = (x + grid.Period / 2f) / grid.Spacing - 0.5f, row = (z + grid.Period / 2f) / grid.Spacing - 0.5f;
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        ushort lake = 0;
        for (int j = -1; j <= 2 && lake == 0; j++)
        for (int i = -1; i <= 2 && lake == 0; i++) lake = _lake[grid.At(left + i, top + j)];
        if (lake == 0) return default;
        Vector4 across = PlanetGround.Weights(column - left), down = PlanetGround.Weights(row - top);
        float inside = 0, most = 0;
        for (int j = 0; j < 4; j++)
        for (int i = 0; i < 4; i++)
        {
            ushort here = _lake[grid.At(left + i - 1, top + j - 1)];
            if (here == 0) continue;
            float weight = across[i] * down[j];
            inside += weight;
            // Two lakes rarely meet; then the one with more ground here counts.
            if (weight > most) (most, lake) = (weight, here);
        }
        float u = (x + grid.Period / 2f) / grid.Period, v = (z + grid.Period / 2f) / grid.Period;
        inside += ShoreNoise * PlanetNoise.Fractal(u, v, grid.Period / ShoreLength, 2, _atlas.Seed + 962) * Math.Clamp(4 * inside * (1 - inside), 0, 1);
        return (lake, inside);
    }
}
