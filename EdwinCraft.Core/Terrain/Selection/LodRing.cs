using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Selection;

/// <summary>
/// Selects LOD1 chunks (32 blocks per side) that extend the view beyond the LOD0 ellipsoid.
/// A LOD1 chunk is a core ring chunk unless all eight of its LOD0 children lie inside the LOD0
/// ellipsoid shrunk by <see cref="InnerMargin"/> chunks, so every LOD0 chunk at the selection
/// edge (which cannot mesh, missing outer neighbors) has a core parent. Meshing needs all 26
/// same-LOD neighbors, so the core is grown by one LOD1 chunk inwards; every core chunk can then
/// mesh and the ring overlaps the LOD0 edge instead of leaving a gap.
/// </summary>
public static class LodRing
{
    public const int InnerMargin = 2;

    /// <param name="playerChunk">The player's LOD0 chunk.</param>
    /// <param name="lod0Horizontal">LOD0 horizontal render distance in LOD0 chunks.</param>
    /// <param name="lod0Vertical">LOD0 vertical render distance in LOD0 chunks.</param>
    /// <param name="lod1Horizontal">Ring horizontal radius in LOD1 chunks.</param>
    /// <param name="lod1Vertical">Ring vertical radius in LOD1 chunks.</param>
    public static HashSet<ChunkCoord> Calculate(ChunkCoord playerChunk, int lod0Horizontal, int lod0Vertical,
        int lod1Horizontal, int lod1Vertical)
    {
        var center = ParentOf(playerChunk);
        int innerH = Math.Max(0, lod0Horizontal - InnerMargin), innerV = Math.Max(0, lod0Vertical - InnerMargin);
        var result = new HashSet<ChunkCoord>();
        for (int x = -lod1Horizontal; x <= lod1Horizontal; x++)
        for (int z = -lod1Horizontal; z <= lod1Horizontal; z++)
        for (int y = -lod1Vertical; y <= lod1Vertical; y++)
        {
            if (!InEllipsoid(x, y, z, lod1Horizontal, lod1Vertical)) continue;
            int cx = center.X + x, cy = center.Y + y, cz = center.Z + z;
            if (AllChildrenInside(cx, cy, cz, playerChunk, innerH, innerV)) continue;
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                if (InEllipsoid(x + dx, y + dy, z + dz, lod1Horizontal, lod1Vertical))
                    result.Add(new ChunkCoord(cx + dx, cy + dy, cz + dz, 1));
        }
        return result;
    }

    /// <summary>The LOD1 chunk containing a LOD0 chunk.</summary>
    public static ChunkCoord ParentOf(ChunkCoord lod0) =>
        new(lod0.X >> 1, lod0.Y >> 1, lod0.Z >> 1, 1);

    /// <summary>The eight LOD0 chunks covered by a LOD1 chunk.</summary>
    public static void Children(ChunkCoord lod1, Span<ChunkCoord> children)
    {
        int i = 0;
        for (int dx = 0; dx < 2; dx++) for (int dy = 0; dy < 2; dy++) for (int dz = 0; dz < 2; dz++)
            children[i++] = new ChunkCoord(lod1.X * 2 + dx, lod1.Y * 2 + dy, lod1.Z * 2 + dz, 0);
    }

    /// <summary>
    /// True when the LOD0 selection will replace this LOD1 chunk: all eight children lie inside the
    /// LOD0 ellipsoid shrunk by <see cref="InnerMargin"/>, where LOD0 chunks have every neighbor and can mesh.
    /// </summary>
    public static bool CoveredByLod0(ChunkCoord lod1, ChunkCoord playerChunk, int lod0Horizontal, int lod0Vertical) =>
        AllChildrenInside(lod1.X, lod1.Y, lod1.Z, playerChunk,
            Math.Max(0, lod0Horizontal - InnerMargin), Math.Max(0, lod0Vertical - InnerMargin));

    /// <summary>True when every LOD0 child of a LOD1 chunk has a published mesh (empty meshes count).</summary>
    public static bool ChildrenResident<T>(ChunkCoord lod1, IReadOnlyDictionary<ChunkCoord, T> loaded)
    {
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        Children(lod1, children);
        foreach (var child in children)
            if (!loaded.ContainsKey(child)) return false;
        return true;
    }

    /// <summary>
    /// Bit i is set when child i (<see cref="Children"/> order: dx * 4 + dy * 2 + dz) has a published mesh.
    /// 0xFF means the LOD0 level fully replaces the LOD1 chunk.
    /// </summary>
    public static byte ResidentChildMask<T>(ChunkCoord lod1, IReadOnlyDictionary<ChunkCoord, T> loaded)
    {
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        Children(lod1, children);
        int mask = 0;
        for (int i = 0; i < 8; i++)
            if (loaded.ContainsKey(children[i])) mask |= 1 << i;
        return (byte)mask;
    }

    private static bool AllChildrenInside(int cx, int cy, int cz, ChunkCoord player, int h, int v)
    {
        for (int dx = 0; dx < 2; dx++) for (int dy = 0; dy < 2; dy++) for (int dz = 0; dz < 2; dz++)
            // X/Z distances go the short way around a wrap-around world (canonical LOD1 vs player chunk).
            if (!InEllipsoid(Delta(cx * 2 + dx - player.X), cy * 2 + dy - player.Y, Delta(cz * 2 + dz - player.Z), h, v)) return false;
        return true;
    }

    private static int Delta(int difference) => WorldWrap.Enabled ? WorldWrap.ChunkDelta(difference, 0) : difference;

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
