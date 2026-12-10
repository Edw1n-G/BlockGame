using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>
/// Selects the far-terrain rings: LOD n chunks (16 * 2^n blocks per side) that extend the view beyond the
/// level below (LOD n-1, or the LOD0 ellipsoid for LOD1). The levels nest like a clipmap: each ring is an
/// ellipsoid of its own radius around the player's chunk at that level, with a hole where the level below
/// takes over.
/// <para>
/// A LOD n chunk is a core ring chunk unless all eight of its LOD n-1 children lie inside the inner level's
/// ellipsoid shrunk by <see cref="InnerMargin"/> chunks, so every chunk at the inner level's edge (which may not
/// mesh, missing outer neighbors) has a core parent. Meshing needs all 26 same-LOD neighbors, so the core is
/// grown by one chunk in every direction; every core chunk can then mesh and the ring overlaps the inner edge instead of
/// leaving a gap. Where both levels exist, the renderer hides the parent octant by octant (see
/// <see cref="ResidentChildMask{T}"/>).
/// </para>
/// </summary>
public static class LodRing
{
    public const int InnerMargin = 2;

    /// <summary>The LOD1 ring around the LOD0 selection (see <see cref="Calculate(int, ChunkCoord, int, int, int, int)"/>).</summary>
    /// <param name="playerChunk">The player's LOD0 chunk.</param>
    /// <param name="lod0Horizontal">LOD0 horizontal render distance in LOD0 chunks.</param>
    /// <param name="lod0Vertical">LOD0 vertical render distance in LOD0 chunks.</param>
    /// <param name="lod1Horizontal">Ring horizontal radius in LOD1 chunks.</param>
    /// <param name="lod1Vertical">Ring vertical radius in LOD1 chunks.</param>
    public static HashSet<ChunkCoord> Calculate(ChunkCoord playerChunk, int lod0Horizontal, int lod0Vertical,
        int lod1Horizontal, int lod1Vertical) =>
        Calculate(1, playerChunk, lod0Horizontal, lod0Vertical, lod1Horizontal, lod1Vertical);

    /// <summary>The ring of one far level.</summary>
    /// <param name="level">The ring's LOD level (1 or more).</param>
    /// <param name="playerChunk">The player's LOD0 chunk.</param>
    /// <param name="innerHorizontal">Horizontal radius of the level below, in its own chunks.</param>
    /// <param name="innerVertical">Vertical radius of the level below, in its own chunks.</param>
    /// <param name="horizontal">This ring's horizontal radius in its own chunks.</param>
    /// <param name="vertical">This ring's vertical radius in its own chunks.</param>
    public static HashSet<ChunkCoord> Calculate(int level, ChunkCoord playerChunk, int innerHorizontal, int innerVertical,
        int horizontal, int vertical)
    {
        if (level < 1) throw new ArgumentOutOfRangeException(nameof(level));
        var center = ParentOf(playerChunk, level);
        var innerCenter = ParentOf(playerChunk, level - 1);
        int innerH = Math.Max(0, innerHorizontal - InnerMargin), innerV = Math.Max(0, innerVertical - InnerMargin);
        var result = new HashSet<ChunkCoord>();
        for (int x = -horizontal; x <= horizontal; x++)
        for (int z = -horizontal; z <= horizontal; z++)
        for (int y = -vertical; y <= vertical; y++)
        {
            if (!InEllipsoid(x, y, z, horizontal, vertical)) continue;
            int cx = center.X + x, cy = center.Y + y, cz = center.Z + z;
            if (AllChildrenInside(cx, cy, cz, level - 1, innerCenter, innerH, innerV)) continue;
            // All 26 neighbors, also past the ellipsoid: every core chunk, the outermost included, can then mesh.
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                result.Add(new ChunkCoord(cx + dx, cy + dy, cz + dz, (byte)level));
        }
        return result;
    }

    /// <summary>
    /// Vertical ring radius of a level, in its own chunks: about the LOD0 vertical distance in blocks (rounded up),
    /// at least four chunks so tall terrain and a high camera still see the ground (the coarse levels are cheap).
    /// LOD1 keeps (v + 1) / 2.
    /// </summary>
    public static int VerticalRadius(int lod0Vertical, int level) =>
        Math.Max(4, (lod0Vertical + (1 << level) - 1) >> level);

    /// <summary>
    /// Smallest radius (in a level's chunks) that keeps the rings nested: where a chunk one level down is left out
    /// because the level below it covers that space, its parent must be left out too, or the parent would draw over
    /// the finer terrain there. Holds when the shrunk inner ellipsoid, grown by one parent chunk, fits in this level's
    /// shrunk ellipsoid: r &gt;= inner / 2 + <see cref="InnerMargin"/> + 1.
    /// </summary>
    public static int NestedRadius(int innerRadius) => (innerRadius + 1) / 2 + InnerMargin + 1;

    /// <summary>The LOD1 chunk containing a LOD0 chunk.</summary>
    public static ChunkCoord ParentOf(ChunkCoord lod0) => ParentOf(lod0, 1);

    /// <summary>The chunk at <paramref name="level"/> containing a chunk of a lower (or the same) level.</summary>
    public static ChunkCoord ParentOf(ChunkCoord chunk, int level)
    {
        int shift = level - chunk.LodLevel;
        if (shift < 0) throw new ArgumentOutOfRangeException(nameof(level));
        if (shift == 0) return chunk;
        // Arithmetic shifts floor negative coordinates; wrap-around worlds re-canonicalize at the parent level.
        return new(chunk.X >> shift, chunk.Y >> shift, chunk.Z >> shift, (byte)level);
    }

    /// <summary>The eight chunks one level below that a LOD n chunk (n >= 1) covers.</summary>
    public static void Children(ChunkCoord parent, Span<ChunkCoord> children)
    {
        if (parent.LodLevel == 0) throw new ArgumentOutOfRangeException(nameof(parent), "LOD0 chunks have no children.");
        byte level = (byte)(parent.LodLevel - 1);
        int i = 0;
        for (int dx = 0; dx < 2; dx++) for (int dy = 0; dy < 2; dy++) for (int dz = 0; dz < 2; dz++)
            children[i++] = new ChunkCoord(parent.X * 2 + dx, parent.Y * 2 + dy, parent.Z * 2 + dz, level);
    }

    /// <summary>
    /// True when the LOD0 selection will replace this LOD1 chunk: all eight children lie inside the
    /// LOD0 ellipsoid shrunk by <see cref="InnerMargin"/>, where LOD0 chunks have every neighbor and can mesh.
    /// </summary>
    public static bool CoveredByLod0(ChunkCoord lod1, ChunkCoord playerChunk, int lod0Horizontal, int lod0Vertical) =>
        CoveredByInner(lod1, playerChunk, lod0Horizontal, lod0Vertical);

    /// <summary>
    /// True when the level below replaces this chunk: all eight children lie inside that level's ellipsoid
    /// (radii in its own chunks, around the player's chunk at that level) shrunk by <see cref="InnerMargin"/>.
    /// </summary>
    public static bool CoveredByInner(ChunkCoord chunk, ChunkCoord playerChunk, int innerHorizontal, int innerVertical)
    {
        int inner = chunk.LodLevel - 1;
        return AllChildrenInside(chunk.X, chunk.Y, chunk.Z, inner, ParentOf(playerChunk, inner),
            Math.Max(0, innerHorizontal - InnerMargin), Math.Max(0, innerVertical - InnerMargin));
    }

    /// <summary>True when every child of a LOD n chunk has a published mesh (empty meshes count).</summary>
    public static bool ChildrenResident<T>(ChunkCoord parent, IReadOnlyDictionary<ChunkCoord, T> loaded) =>
        ResidentChildMask(parent, loaded) == 0xFF;

    /// <summary>
    /// Bit i is set when child i (<see cref="Children"/> order: dx * 4 + dy * 2 + dz) has a published mesh.
    /// 0xFF means the level below fully replaces the chunk.
    /// </summary>
    public static byte ResidentChildMask<T>(ChunkCoord parent, IReadOnlyDictionary<ChunkCoord, T> loaded)
    {
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        Children(parent, children);
        int mask = 0;
        for (int i = 0; i < 8; i++)
            if (loaded.ContainsKey(children[i])) mask |= 1 << i;
        return (byte)mask;
    }

    private static bool AllChildrenInside(int cx, int cy, int cz, int childLevel, ChunkCoord innerCenter, int h, int v)
    {
        for (int dx = 0; dx < 2; dx++) for (int dy = 0; dy < 2; dy++) for (int dz = 0; dz < 2; dz++)
            // X/Z distances go the short way around a wrap-around world (canonical chunk vs player chunk).
            if (!InEllipsoid(Delta(cx * 2 + dx - innerCenter.X, childLevel), cy * 2 + dy - innerCenter.Y,
                    Delta(cz * 2 + dz - innerCenter.Z, childLevel), h, v)) return false;
        return true;
    }

    private static int Delta(int difference, int level) => WorldWrap.Enabled ? WorldWrap.ChunkDelta(difference, level) : difference;

    // Same predicate as the LOD0 selection: (x² + z²)/h² + y²/v² <= 1, with zero radii collapsing an axis.
    private static bool InEllipsoid(int x, int y, int z, int h, int v)
    {
        if (h == 0 && (x != 0 || z != 0)) return false;
        if (v == 0 && y != 0) return false;
        double hp = h == 0 ? 0 : ((double)x * x + (double)z * z) / ((double)h * h);
        double vp = v == 0 ? 0 : (double)y * y / ((double)v * v);
        return hp + vp <= 1;
    }
}
