using System.Numerics;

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
/// Output: two packed records (16 bytes) per triangle. Words 0-2 hold the three corners as 10-bit fixed point per
/// axis, (position + <see cref="Offset"/>) * <see cref="Steps"/>, position in cells from the chunk origin. Word 3 holds the texture layer
/// in bits 0-15 and the octant (x &gt;= 8 -&gt; 4, y &gt;= 8 -&gt; 2, z &gt;= 8 -&gt; 1) of the edge that made the triangle in
/// bits 16-18, so a far chunk can hide the octants where the level below draws. The shader computes a flat normal
/// from the corners (faceted low-poly look). Corners face the air side counter-clockwise.
/// </para>
/// <para>
/// Skirts: where a neighbor at another level (a coarser parent's octant next to finer children, or the other way
/// round) meets this mesh, the two surfaces were sampled at different steps and leave thin cracks. With
/// <c>skirts</c> on, every open edge of an octant's part of the mesh (the chunk's faces and the planes between its
/// octants) gets a strip that slopes <see cref="SkirtDepth"/> cells into the solid side and as far outward, facing away
/// from the octant.
/// Between neighbors at the same level the strips lie under the surface and stay hidden. Skirt triangles carry
/// <see cref="SkirtFlag"/> in word 3, the octant of the quad they hang from, so they hide with it, and in bits 20-25
/// the sides of that octant they lie on (<see cref="SkirtSide"/>), so the shader can drop them where the octant or node
/// across is drawn at the same level and the strip would only stick out.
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
    /// <summary>Records (8 bytes) per triangle.</summary>
    public const int RecordsPerTriangle = 2;
    public const int WordsPerTriangle = 4;
    /// <summary>Bit in word 3 of a skirt triangle.</summary>
    public const uint SkirtFlag = 1u << 19;
    /// <summary>How far skirts reach into the solid side, in cells of the chunk's level.</summary>
    public const float SkirtDepth = 1f;
    /// <summary>Bit of a skirt's side in bits 20-25 of word 3: +X, -X, +Y, -Y, +Z, -Z.</summary>
    public static uint SkirtSide(int axis, bool positive) => 1u << (20 + axis * 2 + (positive ? 0 : 1));

    private const int Cells = Points - 1; // cells -1..15

    /// <summary>Chooses a texture layer for a triangle from its centre (cells, chunk-local) and its unit normal.</summary>
    public delegate ushort MaterialFunc(Vector3 center, Vector3 normal);

    [ThreadStatic] private static Vector3[]? _vertices;
    [ThreadStatic] private static bool[]? _hasVertex;
    [ThreadStatic] private static List<Quad>? _quads;
    [ThreadStatic] private static byte[]? _edgeUses;
    [ThreadStatic] private static byte[]? _solids;
    [ThreadStatic] private static List<uint>[]? _groups;

    /// <summary>A surface quad: its four vertex cells (in winding order around the edge), octant, layer and normal.</summary>
    private record struct Quad(int C0, int C1, int C2, int C3, uint Octant, ushort Layer, Vector3 Normal);

    private static int Index(int x, int y, int z) => (x + 1) + (y + 1) * Points + (z + 1) * Points * Points;
    private static bool Solid(float density) => density < 0;

    /// <summary>Whether the field has both solid and air samples (otherwise there is no surface).</summary>
    public static bool HasSurface(ReadOnlySpan<float> field)
    {
        bool first = Solid(field[0]);
        for (int i = 1; i < PointCount; i++)
            if (Solid(field[i]) != first) return true;
        return false;
    }

    /// <summary>
    /// Appends the packed triangles of the surface in <paramref name="field"/> to <paramref name="words"/>, grouped by
    /// the main axis of their normal in <see cref="FaceGroups.StorageOrder"/> (top, +Z, +X, bottom, -Z, -X), then the
    /// skirts. <paramref name="top"/> holds extra triangles facing straight up (the sea surface) for the top group.
    /// </summary>
    /// <returns>
    /// The groups in records from the first appended word (ungrouped if a group would not fit 16 bits), and the word
    /// at which the skirts start; <c>words.Count</c> when there are none.
    /// </returns>
    public static (FaceGroups Groups, int SkirtStart) Build(ReadOnlySpan<float> field, List<uint> words, MaterialFunc material,
        bool skirts = false, ReadOnlySpan<uint> top = default)
    {
        var groups = _groups ??= [[], [], [], [], [], []];
        foreach (var group in groups) group.Clear();
        groups[0].AddRange(top);
        if (field.Length < PointCount) throw new ArgumentException("Field too small.", nameof(field));
        var vertices = _vertices ??= new Vector3[Cells * Cells * Cells];
        var hasVertex = _hasVertex ??= new bool[Cells * Cells * Cells];
        var quads = _quads ??= [];
        quads.Clear();

        // Solid bits first: most cells are all air or all solid and need no float work.
        var solids = _solids ??= new byte[PointCount];
        for (int i = 0; i < PointCount; i++) solids[i] = Solid(field[i]) ? (byte)1 : (byte)0;

        // One vertex per cell -1..15 with a sign change.
        const int P = Points, P2 = Points * Points;
        Span<float> corner = stackalloc float[8];
        for (int z = -1; z < 16; z++)
        for (int y = -1; y < 16; y++)
        for (int x = -1; x < 16; x++)
        {
            int cell = (x + 1) + (y + 1) * Cells + (z + 1) * Cells * Cells;
            int point = Index(x, y, z);
            // Corner i is at (i & 1, i >> 1 & 1, i >> 2).
            int mask = solids[point] | solids[point + 1] << 1 | solids[point + P] << 2 | solids[point + P + 1] << 3 |
                solids[point + P2] << 4 | solids[point + P2 + 1] << 5 | solids[point + P2 + P] << 6 | solids[point + P2 + P + 1] << 7;
            if (mask == 0 || mask == 0xFF) { hasVertex[cell] = false; continue; }
            for (int i = 0; i < 8; i++) corner[i] = field[point + (i & 1) + ((i >> 1) & 1) * P + (i >> 2) * P2];
            Vector3 sum = Vector3.Zero;
            int crossings = 0;
            for (int e = 0; e < 12; e++)
            {
                int a = EdgeCorners[e * 2], b = EdgeCorners[e * 2 + 1];
                if (((mask >> a) & 1) == ((mask >> b) & 1)) continue;
                float da = corner[a], db = corner[b];
                // NaN is air: put the crossing at the middle of the edge.
                float t = float.IsFinite(da) && float.IsFinite(db) && da != db ? Math.Clamp(da / (da - db), 0f, 1f) : 0.5f;
                sum += Vector3.Lerp(CornerOffset(a), CornerOffset(b), t);
                crossings++;
            }
            vertices[cell] = new Vector3(x, y, z) + sum / crossings;
            hasVertex[cell] = true;
        }

        // One quad per owned edge with a sign change. An edge across the chunk's face (from point -1 to 0, or 15 to 16)
        // belongs to the chunk holding its solid end, like a block face: when only the air side is refined, the finer
        // blocky level draws nothing there, so the face must come from this side.
        for (int z = -1; z < 16; z++)
        for (int y = -1; y < 16; y++)
        for (int x = -1; x < 16; x++)
        {
            int point = Index(x, y, z);
            bool solid = solids[point] != 0;
            uint octant = (uint)((x >= 8 ? 4 : 0) | (y >= 8 ? 2 : 0) | (z >= 8 ? 1 : 0));
            for (int axis = 0; axis < 3; axis++)
            {
                int along = axis == 0 ? x : axis == 1 ? y : z;
                // Only the edge's own axis may start outside the chunk.
                if ((x < 0 || y < 0 || z < 0) && along >= 0) continue;
                if ((x < 0 ? 1 : 0) + (y < 0 ? 1 : 0) + (z < 0 ? 1 : 0) > 1) continue;
                bool next = solids[point + (axis == 0 ? 1 : axis == 1 ? P : P2)] != 0;
                if (next == solid) continue;
                if (along == -1 && !next || along == 15 && !solid) continue;
                // The four cells around the edge: offsets -1/0 on the two other axes.
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                Span<int> p = [x, y, z];
                int i00 = CellIndex(p, u, v, -1, -1), i10 = CellIndex(p, u, v, 0, -1);
                int i11 = CellIndex(p, u, v, 0, 0), i01 = CellIndex(p, u, v, -1, 0);
                Vector3 c00 = vertices[i00], c10 = vertices[i10], c11 = vertices[i11], c01 = vertices[i01];
                // Outward: from the solid end of the edge towards the air end.
                Vector3 outward = Axis(axis) * (solid ? 1 : -1);
                // Split along the shorter diagonal for better-shaped triangles.
                int layer;
                if (Vector3.DistanceSquared(c00, c11) <= Vector3.DistanceSquared(c10, c01))
                {
                    layer = AddTriangle(groups, c00, c10, c11, outward, octant, material);
                    layer = Math.Max(layer, AddTriangle(groups, c00, c11, c01, outward, octant, material));
                }
                else
                {
                    layer = AddTriangle(groups, c00, c10, c01, outward, octant, material);
                    layer = Math.Max(layer, AddTriangle(groups, c10, c11, c01, outward, octant, material));
                }
                if (skirts && layer >= 0)
                {
                    Vector3 normal = Vector3.Cross(c11 - c00, c01 - c10);
                    if (Vector3.Dot(normal, outward) < 0) normal = -normal;
                    float length = normal.Length();
                    normal = length > 1e-6f ? normal / length : outward;
                    quads.Add(new Quad(i00, i10, i11, i01, octant, (ushort)layer, normal));
                }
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
        if (skirts) AddSkirts(words, quads, vertices);
        return (starts[FaceGroups.Count] <= ushort.MaxValue ? new FaceGroups(starts) : default, skirtStart);
    }

    /// <summary>
    /// Adds the skirts: finds the quad edges that only one quad of an octant uses (the open border of that octant's
    /// part of the mesh) and hangs a strip from each.
    /// </summary>
    private static void AddSkirts(List<uint> words, List<Quad> quads, Vector3[] vertices)
    {
        // How often each edge (lower cell, axis) is used per octant; an edge used once is open.
        var uses = _edgeUses ??= new byte[Cells * Cells * Cells * 3 * 8];
        Array.Clear(uses);
        foreach (var quad in quads)
            for (int e = 0; e < 4; e++)
            {
                int slot = EdgeSlot(quad, e);
                if (uses[slot] < 2) uses[slot]++;
            }
        for (int q = 0; q < quads.Count; q++)
        for (int e = 0; e < 4; e++)
        {
            if (uses[EdgeSlot(quads[q], e)] != 1) continue;
            var quad = quads[q];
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
            uint info = quad.Octant | (SkirtFlag >> 16) | (Sides(a, b, quad.Octant) >> 16);
            Pack(words, pa, pb, qb, quad.Layer, info);
            Pack(words, pa, qb, qa, quad.Layer, info);
        }
    }

    private static int EdgeSlot(Quad quad, int edge)
    {
        (int a, int b) = Corners(quad, edge);
        int low = Math.Min(a, b), step = Math.Abs(a - b);
        int axis = step == 1 ? 0 : step == Cells ? 1 : 2;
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

    private static (int A, int B) Corners(Quad quad, int edge) => edge switch
    {
        0 => (quad.C0, quad.C1),
        1 => (quad.C1, quad.C2),
        2 => (quad.C2, quad.C3),
        _ => (quad.C3, quad.C0),
    };

    /// <summary>Appends a flat quad (two triangles) on the plane y = <paramref name="y"/> over cell (x, z), facing up.</summary>
    public static void AddTopQuad(List<uint> words, int x, float y, int z, ushort layer, uint octant)
    {
        Vector3 a = new(x, y, z), b = new(x + 1, y, z), c = new(x + 1, y, z + 1), d = new(x, y, z + 1);
        // Counter-clockwise seen from above (+Y): a, d, c and a, c, b.
        Pack(words, a, d, c, layer, octant);
        Pack(words, a, c, b, layer, octant);
    }

    private static int CellIndex(ReadOnlySpan<int> p, int u, int v, int du, int dv)
    {
        Span<int> c = [p[0], p[1], p[2]];
        c[u] += du;
        c[v] += dv;
        return (c[0] + 1) + (c[1] + 1) * Cells + (c[2] + 1) * Cells * Cells;
    }

    /// <returns>The triangle's texture layer, or -1 if it was degenerate and left out.</returns>
    private static int AddTriangle(List<uint>[] groups, Vector3 a, Vector3 b, Vector3 c, Vector3 outward, uint octant, MaterialFunc material)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        if (Vector3.Dot(normal, outward) < 0) { (b, c) = (c, b); normal = -normal; }
        float length = normal.Length();
        // Degenerate (all corners on one line): nothing to draw.
        if (length < 1e-6f) return -1;
        ushort layer = material((a + b + c) / 3, normal / length);
        // Grouped by the corners as the shader sees them, so rounding cannot move a normal out of its group's cone.
        uint wa = Quantize(a), wb = Quantize(b), wc = Quantize(c);
        Vector3 qa = Decode(wa);
        var words = groups[GroupOf(Vector3.Cross(Decode(wb) - qa, Decode(wc) - qa))];
        words.Add(wa);
        words.Add(wb);
        words.Add(wc);
        words.Add(layer | (octant << 16));
        return layer;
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

    private static void Pack(List<uint> words, Vector3 a, Vector3 b, Vector3 c, ushort layer, uint octant)
    {
        words.Add(Quantize(a));
        words.Add(Quantize(b));
        words.Add(Quantize(c));
        words.Add(layer | (octant << 16));
    }

    private static uint Quantize(Vector3 p)
    {
        static uint Q(float value) => (uint)Math.Clamp((int)MathF.Round((value + Offset) * Steps), 0, 1023);
        return Q(p.X) | (Q(p.Y) << 10) | (Q(p.Z) << 20);
    }

    /// <summary>Decodes one packed corner back to cells (for tests and tools).</summary>
    public static Vector3 Decode(uint word) =>
        new Vector3(word & 1023, (word >> 10) & 1023, (word >> 20) & 1023) / Steps - new Vector3(Offset);

    private static Vector3 Axis(int axis) => axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;
    private static Vector3 CornerOffset(int i) => new(i & 1, (i >> 1) & 1, i >> 2);

    // Corner pairs of the 12 cube edges (corner i = x bit 0, y bit 1, z bit 2).
    private static readonly int[] EdgeCorners =
    [
        0, 1, 2, 3, 4, 5, 6, 7, // along x
        0, 2, 1, 3, 4, 6, 5, 7, // along y
        0, 4, 1, 5, 2, 6, 3, 7, // along z
    ];
}
