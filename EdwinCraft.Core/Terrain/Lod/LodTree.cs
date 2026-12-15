using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>A node the view is missing: <see cref="Node"/> itself (a root), or its eight children.</summary>
public readonly record struct LodRequest(ChunkCoord Node, bool Children, float Priority);

/// <summary>
/// Shape of the far-terrain octree for the current settings. A level n node is a chunk of 16 * 2^n blocks whose cells
/// are 2^n blocks wide; its children are the eight chunks one level below. The roots are the nodes of level
/// <see cref="Top"/> within <see cref="ViewDistance"/>. A node is replaced by its children where it is nearer than its
/// level's refine distance. That distance doubles per level like the cell size, so a cell never looks larger than a
/// fixed angle: the screen-space error is the same on every level.
/// <para>
/// <c>lod.comp</c> walks the tree by these rules every frame and reports missing nodes; <see cref="CollectRequests"/> is
/// its CPU twin. LOD0 is not requested through the tree: physics and edits need its blocks around the player whatever
/// the camera sees, so <c>ChunkRequestor</c> loads it, and level 1 gives way wherever a LOD0 chunk is resident.
/// </para>
/// </summary>
public sealed class LodTree : IEquatable<LodTree>
{
    /// <summary>A refined node returns to the coarser level only this much farther out, so a swaying camera does not flicker.</summary>
    public const float Hysteresis = 1.1f;
    /// <summary>Children stay loaded up to this factor of the refine distance.</summary>
    public const float KeepFactor = 1.25f;
    // Bounds the root grid of worlds whose size no coarser level can tile.
    private const int MaxRootRadius = 32;

    private readonly float[] _refine;

    /// <summary>Coarsest level; 0 means far terrain is off.</summary>
    public int Top { get; }
    /// <summary>Distance in blocks up to which terrain exists; 0 when far terrain is off.</summary>
    public float ViewDistance { get; }
    /// <summary>Per level: nodes nearer than this many blocks are replaced by their children.</summary>
    public ReadOnlySpan<float> RefineDistances => _refine;
    /// <summary>Layout of the node array that holds every node this tree can load, LOD0 included.</summary>
    public LodGrid Grid { get; }

    public LodTree(IClientSettings settings)
    {
        int period = WorldWrap.PeriodChunks;
        float view = Math.Clamp(settings.ViewDistance, GameSettings.MinViewDistance, GameSettings.MaxViewDistance);
        // Half the way around a planet is the farthest point there is.
        if (period > 0) view = Math.Min(view, period * 16 / 2f);
        var refine = new List<float> { 0, float.PositiveInfinity };
        // Where LOD0 is loaded, level 1 must exist below it, or the two would not hide each other.
        float nearest = (Math.Max(settings.RenderDistance, settings.VerticalRenderDistance) + 2) * 16;
        if (settings.Lod)
            while (true)
            {
                int level = refine.Count;
                if (level > 2 && refine[^1] >= view || level > GameSettings.MaxLodLevels ||
                    // A period that is not a whole number of a level's chunks cannot hold that level's grid.
                    period > 0 && period % (1 << level) != 0) break;
                refine.Add(Math.Max(nearest, (float)settings.Lod1Distance * (16 << (level - 1))));
                nearest = refine[^1];
            }
        Top = settings.Lod && (period == 0 || period % 2 == 0) ? refine.Count - 1 : 0;
        _refine = Top == 0 ? [0] : refine.ToArray();
        ViewDistance = Top == 0 ? 0 : Math.Min(view, MaxRootRadius * Size(Top));

        Span<int> horizontal = stackalloc int[Top + 1], vertical = stackalloc int[Top + 1];
        horizontal[0] = WorldWrap.ClampRadius(settings.RenderDistance, 0);
        vertical[0] = settings.VerticalRenderDistance;
        for (int level = 1; level <= Top; level++)
            horizontal[level] = vertical[level] = level == Top ? RootRadius
                // A child lies up to two of its own sizes behind the near side of its parent.
                : (int)MathF.Ceiling(Math.Min(_refine[level + 1], ViewDistance) * KeepFactor / Size(level)) + 2;
        Grid = new LodGrid(horizontal, vertical, period);
    }

    /// <summary>Edge length of a node in blocks.</summary>
    public static int Size(int level) => 16 << level;

    /// <summary>Roots on each side of the camera's root.</summary>
    public int RootRadius => Top == 0 ? 0 : (int)MathF.Ceiling(ViewDistance / Size(Top)) + 1;

    /// <summary>First offset and count of the roots to try on X and Z; a planet has no more than fit around it.</summary>
    public (int First, int Count) RootRange
    {
        get
        {
            int period = WorldWrap.PeriodChunks >> Top, count = 2 * RootRadius + 1;
            return period > 0 && count > period ? (-(period / 2), period) : (-RootRadius, count);
        }
    }

    /// <summary>Distance in blocks from the camera to the nearest point of a node's box, at its copy nearest the camera.</summary>
    public static float Distance(ChunkCoord node, Vector3 camera)
    {
        float half = Size(node.LodLevel) / 2f;
        var center = WorldWrap.NearestImage(new Vector3(node.X, node.Y, node.Z) * (2 * half) + new Vector3(half), camera);
        return Vector3.Max(Vector3.Abs(center - camera) - new Vector3(half), Vector3.Zero).Length();
    }

    public bool ShouldRefine(ChunkCoord node, float distance, bool refined) =>
        distance < _refine[node.LodLevel] * (refined ? Hysteresis : 1);

    /// <summary>Whether the children of a node stay loaded.</summary>
    public bool KeepsChildren(ChunkCoord node, Vector3 camera) =>
        node.LodLevel <= Top && Distance(node, camera) < Math.Min(_refine[node.LodLevel], ViewDistance) * KeepFactor;

    public bool KeepsRoot(ChunkCoord node, Vector3 camera) =>
        node.LodLevel == Top && Distance(node, camera) < ViewDistance + Size(Top) / 2f;

    /// <summary>
    /// Walks the tree from the roots and collects what the view is missing. <paramref name="find"/> returns null for a
    /// node that is not resident, otherwise whether a finer level could show more (see <see cref="ChunkData.IsUniform"/>).
    /// </summary>
    public void CollectRequests(Vector3 camera, Func<ChunkCoord, bool?> find, List<LodRequest> requests)
    {
        if (Top == 0) return;
        var center = ParentOf(ChunkData.WorldToChunkCoord((int)MathF.Floor(camera.X), (int)MathF.Floor(camera.Y), (int)MathF.Floor(camera.Z)), Top);
        int radius = RootRadius;
        var (from, count) = RootRange;
        for (int x = from; x < from + count; x++)
        for (int y = -radius; y <= radius; y++)
        for (int z = from; z < from + count; z++)
        {
            var root = new ChunkCoord(center.X + x, center.Y + y, center.Z + z, (byte)Top);
            float distance = Distance(root, camera);
            if (distance >= ViewDistance) continue;
            if (find(root) is { } detail) { if (detail) Visit(root); }
            else requests.Add(new(root, false, float.MaxValue));
        }

        void Visit(ChunkCoord node)
        {
            float distance = Distance(node, camera);
            if (node.LodLevel < 2 || !ShouldRefine(node, distance, refined: false)) return;
            Span<ChunkCoord> children = stackalloc ChunkCoord[8];
            Children(node, children);
            bool missing = false;
            foreach (var child in children)
                if (find(child) is not { } detail) missing = true;
                else if (detail) Visit(child);
            if (missing) requests.Add(new(node, true, _refine[node.LodLevel] / Math.Max(distance, 1)));
        }
    }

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
    /// Bit i is set when child i (<see cref="Children"/> order: dx * 4 + dy * 2 + dz) has a published mesh (empty meshes
    /// count). 0xFF means the level below fully replaces the chunk.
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

    public bool Equals(LodTree? other) => other is not null && Top == other.Top && ViewDistance == other.ViewDistance &&
        Grid.Equals(other.Grid) && _refine.AsSpan().SequenceEqual(other._refine);
    public override bool Equals(object? obj) => Equals(obj as LodTree);
    public override int GetHashCode() => HashCode.Combine(Top, ViewDistance, Grid.Count);
}
