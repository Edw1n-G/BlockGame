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
    /// <summary>Rivers swing so many blocks to the sides of the way on the map.</summary>
    private const float Swing = 9;
    private const int SwingLength = 128, PiecesPerPoint = 4;
    /// <summary>A lake must be so much deeper than its shore at a point to count there.</summary>
    private const float ShallowLake = 0.3f;
    private const float ShoreNoise = 0.16f;
    /// <summary>About how many blocks a lake's shore lies from where it counts nothing any more.</summary>
    private const float ShoreWidth = 32;
    /// <summary>A river beside a lake of its height joins it where the land between them is narrower than half of this.</summary>
    private const float Joining = 40;
    private const int ShoreLength = 32;

    /// <summary>A straight piece of a river.</summary>
    private readonly record struct Piece(Vector2 From, Vector2 To, float LevelFrom, float LevelTo, float RootFrom, float RootTo);

    private readonly PlanetAtlas _atlas;
    private readonly Piece[] _pieces;
    // Which pieces reach into the square around a point: those of point p are _near[_firstNear[p].._firstNear[p + 1]].
    private readonly int[] _firstNear, _near;
    // Per point the lake it belongs to, from 1; 0 for none.
    private readonly ushort[] _lake;
    private readonly int[] _lakeLevel;

    public PlanetWater(PlanetAtlas atlas)
    {
        _atlas = atlas;
        (_lake, _lakeLevel) = Lakes(atlas);
        _pieces = [.. Rivers()];
        (_firstNear, _near) = Index();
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

    private IEnumerable<Piece> Rivers()
    {
        var grid = _atlas.Grid;
        bool IsStream(int point) => _atlas.IsRiver(point) || _lake[point] != 0 && _atlas.Discharge(point) > PlanetAtlas.RiverDischarge;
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
            if (_atlas.IsSea(down))
                foreach (var piece in Bend(point, after, after * 1.5f, after * 2, (levels[point] + levels[down]) / 2, 0, _atlas.Discharge(point), _atlas.Discharge(point)))
                    yield return piece;
        }
    }

    private Vector2 Way(int from, int to)
    {
        var (columns, rows) = _atlas.Grid.Way(from, to);
        return new Vector2(columns, rows) * _atlas.Grid.Spacing;
    }

    private IEnumerable<Piece> Bend(int point, Vector2 a, Vector2 b, Vector2 c, float levelA, float levelC, float waterA, float waterC)
    {
        // Through a lake there is no channel.
        if (_lake[point] != 0 && levelA == levelC && levelA == _lakeLevel[_lake[point]]) yield break;
        var grid = _atlas.Grid;
        var middle = new Vector2((grid.Column(point) + 0.5f) * grid.Spacing - grid.Period / 2f, (grid.Row(point) + 0.5f) * grid.Spacing - grid.Period / 2f);
        float rootA = MathF.Sqrt(waterA), rootC = MathF.Sqrt(waterC);
        var from = Swung(middle + a);
        for (int i = 1; i <= PiecesPerPoint; i++)
        {
            float t0 = (i - 1f) / PiecesPerPoint, t = (float)i / PiecesPerPoint, o = 1 - t;
            var to = Swung(middle + o * o * a + 2 * o * t * b + t * t * c);
            yield return new Piece(from, to, float.Lerp(levelA, levelC, t0), float.Lerp(levelA, levelC, t), float.Lerp(rootA, rootC, t0), float.Lerp(rootA, rootC, t));
            from = to;
        }
    }

    // Moves every place a little, neighbours nearly alike, so all pieces still meet.
    private Vector2 Swung(Vector2 at)
    {
        int period = _atlas.Grid.Period;
        float u = at.X / period + 0.5f, v = at.Y / period + 0.5f;
        return at + Swing * new Vector2(PlanetNoise.Fractal(u, v, period / SwingLength, 2, _atlas.Seed + 960), PlanetNoise.Fractal(u, v, period / SwingLength, 2, _atlas.Seed + 961));
    }

    // The map rounds its levels; water must never have to run up.
    private float[] Levels(Func<int, bool> isStream)
    {
        var grid = _atlas.Grid;
        var levels = new float[grid.Count];
        var front = new Queue<int>();
        for (int point = 0; point < grid.Count; point++)
        {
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
                levels[above] = _lake[above] != 0 ? MathF.Max(OwnLevel(above), 0) : MathF.Max(OwnLevel(above), levels[point]);
                front.Enqueue(above);
            }
        return levels;

        float OwnLevel(int point) => _lake[point] is var lake and not 0 ? _lakeLevel[lake] : MathF.Max(0, _atlas.LevelAt(point));
    }

    private (int[], int[]) Index()
    {
        var grid = _atlas.Grid;
        var counts = new int[grid.Count + 1];
        for (int i = 0; i < _pieces.Length; i++) ForPoints(i, point => counts[point + 1]++);
        for (int p = 0; p < grid.Count; p++) counts[p + 1] += counts[p];
        var next = counts[..^1];
        var near = new int[counts[^1]];
        for (int i = 0; i < _pieces.Length; i++) ForPoints(i, point => near[next[point]++] = i);
        return (counts, near);

        void ForPoints(int piece, Action<int> visit)
        {
            var p = _pieces[piece];
            float reach = Radius(MathF.Max(p.RootFrom, p.RootTo)) * 2 + BankWidth + 1;
            int First(float a, float b) => (int)MathF.Floor((MathF.Min(a, b) - reach + grid.Period / 2f) / grid.Spacing);
            int Last(float a, float b) => (int)MathF.Floor((MathF.Max(a, b) + reach + grid.Period / 2f) / grid.Spacing);
            for (int row = First(p.From.Y, p.To.Y); row <= Last(p.From.Y, p.To.Y); row++)
            for (int column = First(p.From.X, p.To.X); column <= Last(p.From.X, p.To.X); column++) visit(grid.At(column, row));
        }
    }

    private static float Radius(float root) => NarrowRadius + RadiusPerRoot * root;

    /// <summary>Whether a column may be water or bank; the others need no further question.</summary>
    public bool IsNear(float x, float z)
    {
        int point = _atlas.Grid.PointAt(x, z);
        if (_firstNear[point] != _firstNear[point + 1]) return true;
        for (int row = -2; row <= 2; row++)
        for (int column = -2; column <= 2; column++)
            if (_lake[_atlas.Grid.Offset(point, column, row)] != 0) return true;
        return false;
    }

    /// <summary>
    /// Digs beds and raises banks: changes the height of the ground at a column and how much rock may move it, and returns
    /// the height up to which water stands there, or <see cref="None"/>.
    /// </summary>
    public int Shape(float x, float z, ref float height, ref float rock)
    {
        int water = None;
        float own = height, firm = float.MinValue;
        var (lake, inside) = LakeAt(x, z);
        if (lake != 0)
        {
            int level = _lakeLevel[lake];
            rock *= Math.Clamp(1 - inside * 3, 0, 1);
            if (inside >= 0.5f)
            {
                height = MathF.Min(height, level - Freeboard - (inside - 0.5f) * 3);
                return level;
            }
            // The rim, falling off outwards where the land around is lower.
            firm = level + Freeboard - MathF.Max(0, 0.4f - inside) * 8;
        }

        int point = _atlas.Grid.PointAt(x, z);
        float nearest = float.MaxValue, radius = 0;
        int nearestLevel = 0;
        float depth = 0, into = 0;
        for (int n = _firstNear[point]; n < _firstNear[point + 1]; n++)
        {
            var (distance, along, piece) = To(_pieces[_near[n]], x, z);
            float root = float.Lerp(piece.RootFrom, piece.RootTo, along), r = Radius(root), edge = distance - r;
            int level = (int)MathF.Floor(float.Lerp(piece.LevelFrom, piece.LevelTo, along) + 0.01f);
            if (edge < 0)
            {
                // Where two meet, the lower one takes the water.
                if (water == None || level < water) water = level;
                if (level > water) continue;
                (depth, into) = (MathF.Max(depth, ShallowDepth + DepthPerRoot * root), MathF.Max(into, 1 - distance * distance / (r * r)));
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
        int point = _atlas.Grid.PointAt(x, z);
        for (int n = _firstNear[point]; n < _firstNear[point + 1]; n++)
        {
            var (distance, along, piece) = To(_pieces[_near[n]], x, z);
            float edge = distance - Radius(float.Lerp(piece.RootFrom, piece.RootTo, along));
            if (edge < wider || lake != 0 && Together(inside, edge) < 0
                && (int)MathF.Floor(float.Lerp(piece.LevelFrom, piece.LevelTo, along) + 0.01f) == _lakeLevel[lake]) return true;
        }
        return false;
    }

    // The distance to a piece of a river, and where along it the nearest place lies.
    private (float Distance, float Along, Piece Piece) To(Piece piece, float x, float z)
    {
        float period = _atlas.Grid.Period;
        var at = new Vector2(x + 0.5f, z + 0.5f) - piece.From;
        at -= period * new Vector2(MathF.Round(at.X / period), MathF.Round(at.Y / period));
        var way = piece.To - piece.From;
        float along = Math.Clamp(Vector2.Dot(at, way) / MathF.Max(1e-6f, way.LengthSquared()), 0, 1);
        return (Vector2.Distance(at, way * along), along, piece);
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
