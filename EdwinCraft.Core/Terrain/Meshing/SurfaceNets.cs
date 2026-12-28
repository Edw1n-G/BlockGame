using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Smooth far-terrain surfaces from the density field (naive surface nets). Negative density is solid, as in the
/// generator and the FastNoise2 node editor; NaN counts as air.
/// <para>
/// The field holds <see cref="Points"/>³ samples at local grid points -1..16 (step = the chunk's cell size), x fastest.
/// Every cell with a sign change gets one vertex: the average of the points where its edges cross zero. Every grid
/// edge with a sign change becomes a quad joining the vertices of the four cells around it. A chunk owns the edges
/// whose start point lies in 0..15 on all axes, and reads the one-point border for the cells around them, so it
/// needs no neighbor chunk: two chunks compute the same border vertices from the same samples and meet without a
/// crack.
/// </para>
/// <para>
/// Output: one quad, two packed records (16 bytes), for the two triangles around an edge. The four cells around the edge
/// follow from the edge, so a corner needs only its place inside its cell: 6 bits per axis, in 1/<see cref="Steps"/> of
/// a cell. Bits from the lowest up:
/// <list type="bullet">
/// <item>Word 0: corner 0 (18); the edge's start point + 1, x and y (5 each); its axis (2); whether the triangles share
/// corners 1 and 3 rather than 0 and 2 (1); 0 (1, see <see cref="SkirtBit"/>).</item>
/// <item>Word 1: corner 1 (18), z of the start point + 1 (5), per triangle whether it turns the other way round (2) and
/// whether it is there (2), the highest bits of corner 3 (4).</item>
/// <item>Word 2: corner 2 (18), the lowest bits of corner 3 (14).</item>
/// <item>Word 3: the texture layers of both triangles (16 each).</item>
/// </list>
/// Corners 0 to 3 lie before the edge on both other axes, before it on the second one, behind it on both, and before it on
/// the first one, where the axes after x are y and z, after y are z and x, and after z are x and y. The octant
/// (x &gt;= 8 -&gt; 4, y &gt;= 8 -&gt; 2, z &gt;= 8 -&gt; 1) of the edge's start point is that of its triangles, so a far
/// chunk can hide the octants where the level below draws. The shader computes a flat normal
/// from the corners (faceted low-poly look). Corners face the air side counter-clockwise. <see cref="Triangles"/> reads it all back.
/// </para>
/// <para>
/// Skirts: where a neighbor at another level (a coarser parent's octant next to finer children, or the other way
/// round) meets this mesh, the two surfaces were sampled at different steps and leave thin cracks. With
/// <c>skirts</c> on, every open edge of an octant's part of the mesh (the chunk's faces and the planes between its
/// octants) gets a strip that slopes <see cref="SkirtDepth"/> cells into the solid side and as far outward, facing away
/// from the octant.
/// Between neighbors at the same level the strips lie under the surface and stay hidden. A strip also takes two records.
/// Words 0 and 1 hold the corners at its open edge, 10 bits per axis: (position + <see cref="Offset"/>) * <see cref="Steps"/>,
/// position in cells from the chunk origin; word 0 has <see cref="SkirtBit"/> set. Word 2 holds the way from them to the
/// other two corners (7 bits per axis, signed), the octant of the quad the strip hangs from (3), so it hides with it, and the
/// sides of that octant it lies on (6, see <see cref="SkirtSide"/>), so the shader can drop it where the octant or node
/// across is drawn at the same level and the strip would only stick out. Word 3 is the texture layer.
/// </para>
/// </summary>
public static class SurfaceNets
{
    /// <summary>Samples per axis: local points -1..16.</summary>
    public const int Points = 18;
    public const int PointCount = Points * Points * Points;
    /// <summary>Fixed-point steps per cell (a power of two, so the shader decodes exactly).</summary>
    public const int Steps = 32;
    /// <summary>Packed corners cover -Offset .. 32 - Offset cells: vertices lie in -1..16, skirts reach one cell further.</summary>
    public const int Offset = 2;
    /// <summary>Words per quad, which is two records of 8 bytes.</summary>
    public const int WordsPerQuad = 4;
    /// <summary>Bit in word 0 of a skirt.</summary>
    public const uint SkirtBit = 1u << 31;
    /// <summary>How far skirts reach into the solid side, in cells of the chunk's level.</summary>
    public const float SkirtDepth = 1f;
    /// <summary>Bit of a skirt's side, from the lowest: +X, -X, +Y, -Y, +Z, -Z.</summary>
    public static uint SkirtSide(int axis, bool positive) => 1u << (axis * 2 + (positive ? 0 : 1));

    private const int Cells = Points - 1; // cells -1..15

    /// <summary>Chooses a texture layer for a triangle from its centre (cells, chunk-local) and its unit normal.</summary>
    public delegate ushort MaterialFunc(Vector3 center, Vector3 normal);

    /// <summary>What a thread builds surfaces in; each keeps one.</summary>
    private sealed class Workspace
    {
        /// <summary>
        /// Per cell: the vertex, its place in the cell as it is packed, and where the shader then sees it. Only cells that
        /// have one are up to date.
        /// </summary>
        public readonly Vector3[] Vertices = new Vector3[Cells * Cells * Cells], Rounded = new Vector3[Cells * Cells * Cells];
        public readonly uint[] Places = new uint[Cells * Cells * Cells];
        public readonly List<Quad> Quads = [];
        /// <summary>How often an edge is used (see <see cref="AddSkirts"/>); all zero between two chunks.</summary>
        public readonly byte[] EdgeUses = new byte[Cells * Cells * Cells * 3 * 8];
        /// <summary>Solid points as bits along x, one number per row (y + z * <see cref="Points"/>).</summary>
        public readonly uint[] Solids = new uint[Points * Points];
        public readonly List<uint>[] Groups = [[], [], [], [], [], []];
    }

    [ThreadStatic] private static Workspace? _workspace;

    /// <summary>A surface quad: its four vertex cells (in winding order around the edge), octant, layer and normal.</summary>
    private readonly record struct Quad(int C0, int C1, int C2, int C3, int Axis, uint Octant, ushort Layer, Vector3 Normal);

    private static ReadOnlySpan<int> NextAxis => [1, 2, 0];
    // Corner i of a cell at (i & 1, i >> 1 & 1, i >> 2), and one step along each axis, as x, y, z and nothing.
    private static ReadOnlySpan<float> CornerPlaces =>
        [0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 0, 0, 1, 0, 1, 0, 1, 0, 0, 1, 1, 0, 1, 1, 1, 0];
    private static ReadOnlySpan<float> AxisSteps => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];

    private static bool Solid(float density) => density < 0;

    /// <summary>Whether the field has both solid and air samples (otherwise there is no surface).</summary>
    public static bool HasSurface(ReadOnlySpan<float> field)
    {
        uint first = Solid(field[0]) ? 0xFFu : 0;
        for (int i = 0; i < PointCount; i += 8)
            if (Vector256.LessThan(Vector256.Create(field[i..]), Vector256<float>.Zero).ExtractMostSignificantBits() != first) return true;
        return false;
    }

    // The solid points of a row as bits.
    private static uint SolidRow(ReadOnlySpan<float> row)
    {
        uint bits = Vector256.LessThan(Vector256.Create(row), Vector256<float>.Zero).ExtractMostSignificantBits()
            | Vector256.LessThan(Vector256.Create(row[8..]), Vector256<float>.Zero).ExtractMostSignificantBits() << 8;
        for (int x = 16; x < Points; x++) if (Solid(row[x])) bits |= 1u << x;
        return bits;
    }

    /// <summary>
    /// Appends the packed quads of the surface in <paramref name="field"/> to <paramref name="words"/>, grouped by
    /// the main axis of their triangles' normals in <see cref="FaceGroups.StorageOrder"/> (top, +Z, +X, bottom, -Z, -X), then the
    /// skirts. <paramref name="top"/> holds extra quads facing straight up (the sea surface) for the top group.
    /// </summary>
    /// <returns>
    /// The groups in records from the first appended word (ungrouped if a group would not fit 16 bits), and the word
    /// at which the skirts start; <c>words.Count</c> when there are none.
    /// </returns>
    public static (FaceGroups Groups, int SkirtStart) Build(ReadOnlySpan<float> field, List<uint> words, MaterialFunc material,
        bool skirts = false, ReadOnlySpan<uint> top = default)
    {
        if (field.Length < PointCount) throw new ArgumentException("Field too small.", nameof(field));
        var work = _workspace ??= new();
        var groups = work.Groups;
        foreach (var group in groups) group.Clear();
        groups[0].AddRange(top);
        var quads = work.Quads;
        quads.Clear();
        var solids = work.Solids;
        for (int row = 0; row < solids.Length; row++) solids[row] = SolidRow(field.Slice(row * Points, Points));
        PlaceVertices(field, work);

        // One quad per owned edge with a sign change. An edge across the chunk's face (from point -1 to 0, or 15 to 16)
        // belongs to the chunk holding its solid end, like a block face: when only the air side is refined, the finer
        // blocky level draws nothing there, so the face must come from this side.
        const uint owned = 0x1FFFE; // Start points 0..15; bit 0 is point -1.
        for (int z = -1; z < 16; z++)
        for (int y = -1; y < 16; y++)
        {
            // Only the edge's own axis may start outside the chunk.
            if (y < 0 && z < 0) continue;
            int row = y + 1 + (z + 1) * Points;
            uint solid = solids[row], changeX = 0, changeY = 0, changeZ = 0;
            if (y >= 0 && z >= 0)
            {
                changeX = (solid ^ solid >> 1) & 0x1FFFF;
                if ((solid & 2) == 0) changeX &= ~1u;
                if ((solid & 1u << 16) == 0) changeX &= ~(1u << 16);
            }
            if (z >= 0)
            {
                uint next = solids[row + 1];
                changeY = (solid ^ next) & owned;
                if (y < 0) changeY &= next; else if (y == 15) changeY &= solid;
            }
            if (y >= 0)
            {
                uint next = solids[row + Points];
                changeZ = (solid ^ next) & owned;
                if (z < 0) changeZ &= next; else if (z == 15) changeZ &= solid;
            }
            for (uint left = changeX | changeY | changeZ; left != 0; left &= left - 1)
            {
                int bit = BitOperations.TrailingZeroCount(left), cell = bit + (y + 1) * Cells + (z + 1) * Cells * Cells;
                bool isSolid = (solid >> bit & 1) != 0;
                uint octant = (uint)((bit > 8 ? 4 : 0) | (y >= 8 ? 2 : 0) | (z >= 8 ? 1 : 0));
                if ((changeX >> bit & 1) != 0) AddQuad(work, cell, Cells, Cells * Cells, 0, isSolid, octant, material, skirts);
                if ((changeY >> bit & 1) != 0) AddQuad(work, cell, Cells * Cells, 1, 1, isSolid, octant, material, skirts);
                if ((changeZ >> bit & 1) != 0) AddQuad(work, cell, 1, Cells, 2, isSolid, octant, material, skirts);
            }
        }
        int first = words.Count;
        Span<int> starts = stackalloc int[FaceGroups.Count + 1];
        for (int group = 0; group < FaceGroups.Count; group++)
        {
            starts[group] = (words.Count - first) / 2;
            words.AddRange(groups[group]);
        }
        starts[FaceGroups.Count] = (words.Count - first) / 2;
        int skirtStart = words.Count;
        if (skirts) AddSkirts(words, work);
        return (starts[FaceGroups.Count] <= ushort.MaxValue ? new FaceGroups(starts) : default, skirtStart);
    }

    /// <summary>One vertex for every cell -1..15 with a sign change.</summary>
    private static void PlaceVertices(ReadOnlySpan<float> field, Workspace work)
    {
        var solids = work.Solids;
        for (int z = 0; z < Cells; z++)
        for (int y = 0; y < Cells; y++)
        {
            int row = y + z * Points;
            uint a = solids[row], b = solids[row + 1], c = solids[row + Points], d = solids[row + Points + 1];
            uint any = a | b | c | d, all = a & b & c & d;
            // Corners are both solid and air.
            for (uint left = (any | any >> 1) & ~(all & all >> 1) & (1u << Cells) - 1; left != 0; left &= left - 1)
            {
                int x = BitOperations.TrailingZeroCount(left);
                // Corner i is at (i & 1, i >> 1 & 1, i >> 2).
                uint corners = (a >> x & 3) | (b >> x & 3) << 2 | (c >> x & 3) << 4 | (d >> x & 3) << 6;
                PlaceVertex(field, work, x, y, z, corners);
            }
        }
    }

    private static void PlaceVertex(ReadOnlySpan<float> field, Workspace work, int x, int y, int z, uint corners)
    {
        // Edges along an axis join the corners that differ in its bit.
        uint changes = ((corners ^ corners >> 1) & 0x55) | ((corners ^ corners >> 2) & 0x33) << 8 | ((corners ^ corners >> 4) & 0x0F) << 16;
        int point = x + y * Points + z * Points * Points, crossings = BitOperations.PopCount(changes);
        var sum = Vector128<float>.Zero;
        for (; changes != 0; changes &= changes - 1)
        {
            int edge = BitOperations.TrailingZeroCount(changes), axis = edge >> 3, corner = edge & 7;
            int from = point + (corner & 1) + (corner >> 1 & 1) * Points + (corner >> 2) * Points * Points;
            float da = field[from], db = field[from + (axis == 0 ? 1 : axis == 1 ? Points : Points * Points)];
            // NaN is air: put the crossing at the middle of the edge.
            float t = float.IsFinite(da) && float.IsFinite(db) ? Math.Clamp(da / (da - db), 0f, 1f) : 0.5f;
            sum += Vector128.Create(CornerPlaces[(corner * 4)..]) + Vector128.Create(AxisSteps[(axis * 4)..]) * t;
        }
        int cell = x + y * Cells + z * Cells * Cells;
        var vertex = new Vector3(x - 1, y - 1, z - 1) + (sum / crossings).AsVector3();
        work.Vertices[cell] = vertex;
        uint packed = Quantize(vertex);
        work.Rounded[cell] = Decode(packed);
        // The cell reaches from x - 1 to x.
        packed -= (uint)((x + 1) * Steps | (y + 1) * Steps << 10 | (z + 1) * Steps << 20);
        work.Places[cell] = packed & 63 | (packed >> 10 & 63) << 6 | packed >> 20 << 12;
    }

    /// <summary>
    /// Adds the quad of the edge that starts at the lowest corner of <paramref name="cell"/> and joins the vertices of the
    /// four cells around it, the others <paramref name="u"/> and <paramref name="v"/> before it.
    /// </summary>
    private static void AddQuad(Workspace work, int cell, int u, int v, int axis, bool solid, uint octant, MaterialFunc material, bool skirts)
    {
        int i00 = cell - u - v, i10 = cell - v, i11 = cell, i01 = cell - u;
        var vertices = work.Vertices;
        Vector3 c00 = vertices[i00], c10 = vertices[i10], c11 = vertices[i11], c01 = vertices[i01];
        // Outward: from the solid end of the edge towards the air end.
        var outward = Vector128.Create(AxisSteps[(axis * 4)..]).AsVector3();
        if (!solid) outward = -outward;
        // Split along the shorter diagonal for better-shaped triangles.
        bool other = Vector3.DistanceSquared(c00, c11) > Vector3.DistanceSquared(c10, c01);
        var first = other ? Describe(work, i00, i10, i01, outward, material) : Describe(work, i00, i10, i11, outward, material);
        var second = other ? Describe(work, i10, i11, i01, outward, material) : Describe(work, i00, i11, i01, outward, material);
        var places = work.Places;
        uint last = places[i01];
        uint word0 = places[i00] | (uint)(cell % Cells) << 18 | (uint)(cell / Cells % Cells) << 23 | (uint)axis << 28 | (other ? 1u << 30 : 0);
        uint word1 = places[i10] | (uint)(cell / (Cells * Cells)) << 18 | (first.Turned ? 1u << 23 : 0) | (second.Turned ? 1u << 24 : 0) | last >> 14 << 27;
        uint word2 = places[i11] | last << 18;
        uint word3 = first.Layer | (uint)second.Layer << 16;
        if (first.Group == second.Group && first.Group >= 0) Append(work.Groups[first.Group], word0, word1 | 3u << 25, word2, word3);
        else
        {
            if (first.Group >= 0) Append(work.Groups[first.Group], word0, word1 | 1u << 25, word2, word3);
            if (second.Group >= 0) Append(work.Groups[second.Group], word0, word1 | 2u << 25, word2, word3);
        }
        int layer = Math.Max(first.Group < 0 ? -1 : first.Layer, second.Group < 0 ? -1 : second.Layer);
        if (!skirts || layer < 0) return;
        Vector3 normal = Vector3.Cross(c11 - c00, c01 - c10);
        if (Vector3.Dot(normal, outward) < 0) normal = -normal;
        float length = normal.Length();
        normal = length > 1e-6f ? normal / length : outward;
        work.Quads.Add(new Quad(i00, i10, i11, i01, axis, octant, (ushort)layer, normal));
    }

    private static void Append(List<uint> words, uint word0, uint word1, uint word2, uint word3)
    {
        int start = words.Count;
        CollectionsMarshal.SetCount(words, start + WordsPerQuad);
        var to = CollectionsMarshal.AsSpan(words)[start..];
        to[3] = word3;
        (to[0], to[1], to[2]) = (word0, word1, word2);
    }

    /// <summary>
    /// Adds the skirts: finds the quad edges that only one quad of an octant uses (the open border of that octant's
    /// part of the mesh) and hangs a strip from each.
    /// </summary>
    private static void AddSkirts(List<uint> words, Workspace work)
    {
        var quads = CollectionsMarshal.AsSpan(work.Quads);
        var (vertices, uses) = (work.Vertices, work.EdgeUses);
        // How often each edge (lower cell, axis) is used per octant; an edge used once is open.
        foreach (ref readonly var quad in quads)
            for (int e = 0; e < 4; e++)
            {
                int slot = EdgeSlot(quad, e);
                if (uses[slot] < 2) uses[slot]++;
            }
        foreach (ref readonly var quad in quads)
        for (int e = 0; e < 4; e++)
        {
            if (uses[EdgeSlot(quad, e)] != 1) continue;
            (int a, int b) = Corners(quad, e);
            Vector3 pa = vertices[a], pb = vertices[b];
            Vector3 center = (vertices[quad.C0] + vertices[quad.C1] + vertices[quad.C2] + vertices[quad.C3]) / 4;
            Vector3 away = (pa + pb) / 2 - center;
            // Along the surface, square to the edge, away from the quad.
            Vector3 outward = Vector3.Cross(pb - pa, quad.Normal);
            float outwardLength = outward.Length();
            outward = outwardLength > 1e-6f ? outward / outwardLength : Vector3.Zero;
            if (Vector3.Dot(outward, away) < 0) outward = -outward;
            // Into the solid and outward: the strip also covers the gap seen from above, where the neighbor's
            // surface starts a little beyond this one's last vertex.
            Vector3 offset = (outward - quad.Normal) * SkirtDepth;
            Vector3 qa = pa + offset, qb = pb + offset;
            // Face away from the quad, toward the neighbor the strip covers.
            if (Vector3.Dot(Vector3.Cross(pb - pa, qa - pa), away) < 0) (pa, pb, qa, qb) = (pb, pa, qb, qa);
            uint start = Quantize(pa), down = Quantize(qa);
            uint Way(int shift) => ((down >> shift & 1023) - (start >> shift & 1023)) & 127;
            Append(words, start | SkirtBit, Quantize(pb), Way(0) | Way(10) << 7 | Way(20) << 14 | quad.Octant << 21 | Sides(a, b, quad.Octant) << 24, quad.Layer);
        }
        foreach (ref readonly var quad in quads)
            for (int e = 0; e < 4; e++) uses[EdgeSlot(quad, e)] = 0;
    }

    // The lower cell of an edge, and the axis from there to the other: see the order of the corners in AddQuad.
    private static int EdgeSlot(in Quad quad, int edge)
    {
        int low = edge switch { 1 => quad.C1, 2 => quad.C3, _ => quad.C0 }, axis = NextAxis[quad.Axis];
        if ((edge & 1) != 0) axis = NextAxis[axis];
        return ((low * 3 + axis) << 3) | (int)quad.Octant;
    }

    /// <summary>The sides of the octant the edge between two vertex cells lies on (see <see cref="SkirtSide"/>).</summary>
    private static uint Sides(int a, int b, uint octant)
    {
        uint sides = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            int ca = Coordinate(a, axis), cb = Coordinate(b, axis);
            if (ca != cb) continue;
            // An octant's quads use vertex cells -1..7 (low half) or 7..15 (high half) on each axis.
            bool high = (octant & (4u >> axis)) != 0;
            if (ca == (high ? 15 : 7)) sides |= SkirtSide(axis, true);
            if (ca == (high ? 7 : -1)) sides |= SkirtSide(axis, false);
        }
        return sides;
    }

    private static int Coordinate(int cell, int axis) => axis switch
    {
        0 => cell % Cells - 1,
        1 => cell / Cells % Cells - 1,
        _ => cell / (Cells * Cells) - 1,
    };

    private static (int A, int B) Corners(in Quad quad, int edge) => edge switch
    {
        0 => (quad.C0, quad.C1),
        1 => (quad.C1, quad.C2),
        2 => (quad.C2, quad.C3),
        _ => (quad.C3, quad.C0),
    };

    /// <summary>Appends a flat quad on the plane y = <paramref name="y"/> (1 to 16) over cell (x, z), facing up.</summary>
    public static void AddTopQuad(List<uint> words, int x, int y, int z, ushort layer)
    {
        // As if it lay around the upright edge that ends at (x, y, z): every corner at the far end of its cell.
        const uint end = Steps | Steps << 6 | Steps << 12;
        words.AddRange([end | (uint)(x + 1) << 18 | (uint)y << 23 | 1u << 28, end | (uint)(z + 1) << 18 | 3u << 25 | end >> 14 << 27, end | end << 18, layer | (uint)layer << 16]);
    }

    /// <returns>The triangle's group, or -1 if it is degenerate and left out; its texture layer; and whether its last two corners change places.</returns>
    private static (int Group, ushort Layer, bool Turned) Describe(Workspace work, int ia, int ib, int ic, Vector3 outward, MaterialFunc material)
    {
        Vector3 a = work.Vertices[ia], b = work.Vertices[ib], c = work.Vertices[ic];
        Vector3 normal = Vector3.Cross(b - a, c - a);
        bool turned = Vector3.Dot(normal, outward) < 0;
        if (turned) { (b, c, ib, ic) = (c, b, ic, ib); normal = -normal; }
        float length = normal.Length();
        // Degenerate (all corners on one line): nothing to draw.
        if (length < 1e-6f) return (-1, 0, false);
        ushort layer = material((a + b + c) / 3, normal / length);
        // Grouped by the corners as the shader sees them, so rounding cannot move a normal out of its group's cone.
        Vector3 qa = work.Rounded[ia];
        return (GroupOf(Vector3.Cross(work.Rounded[ib] - qa, work.Rounded[ic] - qa)), layer, turned);
    }

    /// <summary>
    /// Storage position (see <see cref="FaceGroups.StorageOrder"/>) of a triangle: the main axis of its normal. Its
    /// normal is then at most 54.7 degrees off that axis, which <see cref="FaceGroups.SmoothVisibleMask"/> relies on.
    /// </summary>
    internal static int GroupOf(Vector3 normal)
    {
        Vector3 a = Vector3.Abs(normal);
        if (a.Y >= a.X && a.Y >= a.Z) return normal.Y >= 0 ? 0 : 3;
        if (a.Z >= a.X) return normal.Z >= 0 ? 1 : 4;
        return normal.X >= 0 ? 2 : 5;
    }

    private static uint Quantize(Vector3 p)
    {
        // Rounds halves to even.
        var steps = Vector128.ConvertToInt32(Vector128.Round((p.AsVector128() + Vector128.Create((float)Offset)) * Steps));
        steps = Vector128.Min(Vector128.Max(steps, Vector128<int>.Zero), Vector128.Create(1023));
        return (uint)(steps[0] | steps[1] << 10 | steps[2] << 20);
    }

    /// <summary>A triangle as the shader sees it; <paramref name="Sides"/> (see <see cref="SkirtSide"/>) is 0 unless it is part of a skirt.</summary>
    public readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, ushort Layer, uint Octant, bool Skirt, uint Sides);

    /// <summary>Reads packed quads the way shader.vert does (for tests and tools).</summary>
    public static IEnumerable<Triangle> Triangles(IReadOnlyList<uint> words)
    {
        for (int i = 0; i < words.Count; i += WordsPerQuad)
        {
            uint word0 = words[i], word1 = words[i + 1], word2 = words[i + 2], word3 = words[i + 3];
            if ((word0 & SkirtBit) != 0)
            {
                Vector3 pa = Decode(word0), pb = Decode(word1);
                Vector3 qa = Lower(word0), qb = Lower(word1);
                Vector3 Lower(uint word)
                {
                    int Q(int axis) => Math.Max(0, (int)(word >> axis * 10 & 1023) + ((int)(word2 << 25 - axis * 7) >> 25));
                    return new Vector3(Q(0), Q(1), Q(2)) / Steps - new Vector3(Offset);
                }
                yield return new(pa, pb, qb, (ushort)word3, word2 >> 21 & 7, true, word2 >> 24);
                yield return new(pa, qb, qa, (ushort)word3, word2 >> 21 & 7, true, word2 >> 24);
                continue;
            }
            var edge = new Vector3(word0 >> 18 & 31, word0 >> 23 & 31, word1 >> 18 & 31);
            int axis = (int)(word0 >> 28 & 3);
            uint octant = (edge.X > 8 ? 4u : 0) | (edge.Y > 8 ? 2u : 0) | (edge.Z > 8 ? 1u : 0);
            Vector3 Corner(uint place, int first, int second)
            {
                var at = edge - Vector3.One + new Vector3(place & 63, place >> 6 & 63, place >> 12 & 63) / Steps;
                at[(axis + 1) % 3] -= 1 - first;
                at[(axis + 2) % 3] -= 1 - second;
                return at;
            }
            Vector3[] corners = [Corner(word0, 0, 0), Corner(word1, 1, 0), Corner(word2, 1, 1), Corner(word2 >> 18 | word1 >> 27 << 14, 0, 1)];
            bool other = (word0 >> 30 & 1) != 0;
            for (int triangle = 0; triangle < 2; triangle++)
            {
                if ((word1 >> 25 + triangle & 1) == 0) continue;
                var (a, b, c) = triangle == 0 ? (0, 1, other ? 3 : 2) : (other ? 1 : 0, 2, 3);
                if ((word1 >> 23 + triangle & 1) != 0) (b, c) = (c, b);
                yield return new(corners[a], corners[b], corners[c], (ushort)(word3 >> 16 * triangle), octant, false, 0);
            }
        }
    }

    /// <summary>Decodes one corner of a skirt back to cells.</summary>
    private static Vector3 Decode(uint word) =>
        new Vector3(word & 1023, (word >> 10) & 1023, (word >> 20) & 1023) / Steps - new Vector3(Offset);
}
