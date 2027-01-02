using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Planet.Deep;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Loads the far-terrain nodes the view asks for and unloads those it has moved away from. The requests come from
/// <c>lod.comp</c> a few frames late (or from <see cref="LodTree.CollectRequests"/>) and repeat every frame until the
/// node is resident, so dropping one is harmless: only the most important ones start, and the rest ask again with a
/// priority that fits the new camera position. Children load and unload as one group of eight, and a parent stays
/// loaded while its children are, so there is always a coarser node to draw. Main thread only.
/// </summary>
/// <param name="hasDeep">Whether there is a deep world, of which only the viewer's side is loaded (<see cref="DeepSide"/>).</param>
public sealed class LodStreamer(ChunkProvider provider, GameSettings settings, bool hasDeep = false)
{
    /// <summary>
    /// Nodes that may be loading at once: enough to keep every worker busy until the next frame asks for more, few enough
    /// that priorities matter.
    /// </summary>
    public const int MaxPending = 4096;
    private const float SweepDistance = 16;
    private const long RetryMilliseconds = 1000;

    // Nodes whose children are loaded or loading.
    private readonly HashSet<ChunkCoord> _parents = [];
    private readonly HashSet<ChunkCoord> _roots = [];
    private readonly HashSet<ChunkCoord> _pending = [];
    private readonly List<ChunkCoord> _scratch = [];
    private readonly List<LodRequest> _sorted = [];
    private LodTree? _tree;
    private bool _smooth;
    private Vector3 _sweptAt;
    private long _nextRetry;
    private int _open;

    /// <summary>The tree for the current settings; rebuilt only when they change.</summary>
    public LodTree Tree { get; private set; } = new(settings);
    private (bool, int, int, int, int, int) _treeKey = KeyOf(settings);
    /// <summary>Nothing is loading and the last requests were empty.</summary>
    public bool Settled => _open == 0 && _pending.Count == 0;
    public int PendingCount => _pending.Count;
    /// <summary>Far nodes loaded or loading.</summary>
    public int NodeCount => _roots.Count + _parents.Count * 8;

    /// <summary>Reads the settings again. Call after they or the world's wrap period changed.</summary>
    public void RefreshTree()
    {
        var key = KeyOf(settings);
        if (key == _treeKey) return;
        _treeKey = key;
        var tree = new LodTree(settings);
        if (!tree.Equals(Tree)) Tree = tree;
    }

    private static (bool, int, int, int, int, int) KeyOf(GameSettings s) =>
        (s.Lod, s.ViewDistance, s.Lod1Distance, s.RenderDistance, s.VerticalRenderDistance, WorldWrap.PeriodChunks);

    /// <summary>Starts the most important requests and unloads what the camera left behind. Call once per frame.</summary>
    public void Update(Vector3 camera, ReadOnlySpan<LodRequest> requests)
    {
        RefreshTree();
        if (!ReferenceEquals(_tree, Tree) || _smooth != settings.SmoothFarTerrain)
        {
            // Other roots, or chunks that are generated differently: start over.
            if (_tree?.Top != Tree.Top || _smooth != settings.SmoothFarTerrain) UnloadAll();
            (_tree, _smooth) = (Tree, settings.SmoothFarTerrain);
            Sweep(camera);
        }
        else if (Vector3.DistanceSquared(WorldWrap.NearestImage(_sweptAt, camera), camera) > SweepDistance * SweepDistance) Sweep(camera);

        if (hasDeep) ChooseSide(DeepSides.Of(camera.Y, provider.Side));

        var loaded = provider.LoadedChunks;
        _pending.RemoveWhere(loaded.ContainsKey);
        if (Environment.TickCount64 >= _nextRetry)
        {
            // The provider skips what is loading; this only revives requests whose job failed or was rejected.
            foreach (var coord in _pending) provider.RequestChunkInBackground(coord);
            _nextRetry = Environment.TickCount64 + RetryMilliseconds;
        }

        _sorted.Clear();
        foreach (var request in requests)
            if (request.Children ? !_parents.Contains(request.Node) && IsKnown(request.Node) && Tree.KeepsChildren(request.Node, camera)
                                 : !_roots.Contains(request.Node) && Tree.KeepsRoot(request.Node, camera))
                _sorted.Add(request);
        _open = _sorted.Count;
        CollectionsMarshal.AsSpan(_sorted).Sort((a, b) => b.Priority.CompareTo(a.Priority));
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        foreach (var request in _sorted)
        {
            if (_pending.Count >= MaxPending) break;
            if (!request.Children)
            {
                if (_roots.Add(request.Node)) Load(request.Node);
                continue;
            }
            if (!_parents.Add(request.Node)) continue;
            LodTree.Children(request.Node, children);
            foreach (var child in children) Load(child);
        }
    }

    // Loads the far chunks again that look different from the other side of the closed rock.
    private void ChooseSide(DeepSide side)
    {
        var before = provider.Side;
        if (side == before) return;
        provider.Side = side;
        _scratch.Clear();
        // Nothing below a node that is hidden now is needed.
        foreach (var parent in _parents) if (side.Hides(parent)) _scratch.Add(parent);
        foreach (var parent in _scratch) { _parents.Remove(parent); UnloadChildren(parent); }
        _scratch.Clear();
        _scratch.AddRange(_roots);
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        foreach (var parent in _parents)
        {
            LodTree.Children(parent, children);
            _scratch.AddRange(children);
        }
        foreach (var node in _scratch)
        {
            if (!DeepSides.Changes(node, before, side)) continue;
            Unload(node);
            Load(node);
        }
    }

    // A late request may name a node that was unloaded meanwhile; its children would have nothing to replace.
    private bool IsKnown(ChunkCoord node) => node.LodLevel >= 2 &&
        (node.LodLevel == Tree.Top ? _roots.Contains(node) : _parents.Contains(LodTree.ParentOf(node, node.LodLevel + 1)));

    private void Load(ChunkCoord coord)
    {
        _pending.Add(coord);
        provider.RequestChunkInBackground(coord);
    }

    private void Unload(ChunkCoord coord)
    {
        _pending.Remove(coord);
        provider.UnloadChunk(coord);
    }

    private void UnloadChildren(ChunkCoord parent)
    {
        Span<ChunkCoord> children = stackalloc ChunkCoord[8];
        LodTree.Children(parent, children);
        foreach (var child in children) Unload(child);
    }

    // Distances grow from parent to child and keep distances shrink, so a node never outlives its parent.
    private void Sweep(Vector3 camera)
    {
        _sweptAt = camera;
        _scratch.Clear();
        foreach (var parent in _parents) if (!Tree.KeepsChildren(parent, camera)) _scratch.Add(parent);
        foreach (var parent in _scratch) { _parents.Remove(parent); UnloadChildren(parent); }
        _scratch.Clear();
        foreach (var root in _roots) if (!Tree.KeepsRoot(root, camera)) _scratch.Add(root);
        foreach (var root in _scratch)
        {
            _roots.Remove(root);
            Unload(root);
        }
    }

    private void UnloadAll()
    {
        foreach (var parent in _parents) UnloadChildren(parent);
        foreach (var root in _roots) Unload(root);
        Forget();
    }

    /// <summary>Forgets every node, for after the provider dropped all chunks; the view asks for them again.</summary>
    public void Forget()
    {
        _parents.Clear(); _roots.Clear(); _pending.Clear();
    }
}
