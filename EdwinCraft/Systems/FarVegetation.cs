using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;

namespace EdwinCraft.Systems;

/// <summary>
/// Trees and bushes beyond the tree meshes, at the very blocks they stand on up close: tiles around the player are
/// filled on worker threads by the same <see cref="VegetationGenerator"/> the <see cref="Forest"/> plants from, and
/// tiles the player has been to show the forest as it is now (grown, trimmed away, planted). Owned by
/// <see cref="Trees"/>; main thread only.
/// </summary>
public sealed class FarVegetation : IDisposable
{
    /// <summary>Tiles waiting for a worker: enough for a frame of work, few enough that a moving player gets the near ones first.</summary>
    public const int MaxPending = 96;
    /// <summary>Tiles stored per frame at most, and seconds before a changed tile is stored again.</summary>
    private const int MaxStoredPerFrame = 48;
    private const float ChangedSeconds = 2;
    /// <summary>The tiles are chosen again after the player moved this far.</summary>
    private const float ReselectDistance = 64;

    private sealed class Tile
    {
        public int Start, Count, Slot;
        public float StoredAt;
        // Above the tile's bottom: from the lowest ground to the highest tip.
        public float Bottom, Top;
        /// <summary>What casts the plants' shadows; null on a card that cannot trace rays.</summary>
        public RayShape? Shape;
    }

    // Crowns reach over the edge of their tile.
    private const float CrownReach = 14;

    private readonly EngineContext _context;
    private readonly Forest _forest;
    private readonly PlantSprites _sprites;
    private readonly FarPlantRenderer _renderer;
    private readonly VegetationLoader<FarPlant[]> _loader;
    private readonly Dictionary<VegetationTile, Tile> _tiles = new();
    // The tiles with plants: more than half are bare rock or sky, and drawing need not look at those.
    private readonly Dictionary<VegetationTile, Tile> _filled = new();
    private readonly HashSet<VegetationTile> _changed = [];
    private readonly List<VegetationTile> _scratch = [];
    private List<VegetationTile> _wanted = [];
    private HashSet<VegetationTile> _wantedSet = [];
    private Task<(List<VegetationTile>, HashSet<VegetationTile>, Vector3, float)>? _selecting;
    private Vector3 _selectedAt;
    private float _selectedRadius = -1;
    // Every wanted tile before this one is stored or on its way.
    private int _next;
    private float _time;

    public FarVegetation(Gpu gpu, EngineContext context, Forest forest, TreeRenderer trees, VegetationGenerator generator)
    {
        _context = context;
        _forest = forest;
        _sprites = new PlantSprites(forest.Species);
        _renderer = new FarPlantRenderer(gpu, trees, _sprites);
        _loader = new(context.JobScheduler, JobPriority.Background, tile => FarPlant.Pack(tile, generator.Generate(tile), _sprites));
        forest.RegionChanged += OnRegionChanged;
    }

    private float Radius => FarPlantSelection.Radius(_context.Settings);

    private void OnRegionChanged(ForestRegion region)
    {
        const int regions = VegetationTile.Size / Forest.RegionSize, layers = VegetationTile.Size / Forest.LayerHeight;
        _changed.Add(new(FloorDiv(region.X, regions), FloorDiv(region.Layer, layers), FloorDiv(region.Z, regions)));
        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
    }

    /// <summary>Forgets everything (the terrain was replaced).</summary>
    public void Clear()
    {
        _loader.Clear();
        _changed.Clear();
        foreach (var tile in _tiles.Keys.ToList()) Drop(tile);
        _next = 0;
    }

    /// <summary>The generator gives other plants there now: the tile is made again if it is shown.</summary>
    public void Renew(VegetationTile tile)
    {
        if (!_tiles.ContainsKey(tile) || _forest.IsPlanted(tile)) return;
        Drop(tile);
        _next = 0;
    }

    /// <summary>Loads and drops tiles around the player. Call once per frame.</summary>
    public void Update(Vector3 player, float seconds)
    {
        _time += seconds;
        Select(player);
        for (int n = 0; n < MaxStoredPerFrame && _loader.TryTake(out var tile, out var plants); n++)
            if (_wantedSet.Contains(tile) && !_tiles.ContainsKey(tile)) Store(tile, plants);
        StoreChanged();
        for (; _next < _wanted.Count && _loader.Pending < MaxPending; _next++)
        {
            var tile = _wanted[_next];
            if (!_tiles.ContainsKey(tile)) _loader.Request(tile);
        }
    }

    // Choosing and sorting tens of thousands of tiles takes milliseconds, so it happens beside the frame.
    private void Select(Vector3 player)
    {
        float radius = Radius;
        if (_selecting is { IsCompleted: true } done)
        {
            _selecting = null;
            (_wanted, _wantedSet, _selectedAt, _selectedRadius) = done.GetAwaiter().GetResult();
            _next = 0;
            _scratch.Clear();
            foreach (var key in _tiles.Keys) if (!_wantedSet.Contains(key)) _scratch.Add(key);
            foreach (var key in _scratch) Drop(key);
        }
        if (_selecting is null && (radius != _selectedRadius || Vector3.Distance(WorldWrap.NearestImage(_selectedAt, player), player) > ReselectDistance))
            _selecting = Task.Run(() =>
            {
                // Tiles that come near next are ready before they are needed.
                var tiles = radius > 0 ? FarPlantSelection.Around(player, radius + ReselectDistance * 2) : [];
                return (tiles, tiles.ToHashSet(), player, radius);
            });
    }

    private void StoreChanged()
    {
        if (_changed.Count == 0) return;
        foreach (var key in _changed)
        {
            if (_tiles.TryGetValue(key, out var tile) && _time - tile.StoredAt < ChangedSeconds) continue;
            _changed.Remove(key);
            if (tile is null) return; // It will be right when it loads.
            if (!_forest.IsPlanted(key))
            {
                // Another player felled something here.
                Drop(key);
                _next = 0;
                return;
            }
            Store(key, FarPlant.Pack(key, _forest.TreesIn(key), _sprites));
            return; // One a frame is plenty.
        }
    }

    private void Store(VegetationTile key, FarPlant[] plants)
    {
        if (_forest.IsPlanted(key)) plants = FarPlant.Pack(key, _forest.TreesIn(key), _sprites);
        else if (_forest.HasPendingCuts)
            plants = plants.Where(p => { var c = p.Cell(key); return !_forest.IsFelledElsewhere(c.X, c.Y, c.Z); }).ToArray();
        Drop(key);
        var tile = _tiles[key] = new Tile { StoredAt = _time, Bottom = float.MaxValue, Top = float.MinValue };
        if (plants.Length == 0 || _renderer.Add(key, plants) is not { } place) return;
        (tile.Start, tile.Slot) = place;
        tile.Count = plants.Length;
        _filled[key] = tile;
        tile.Shape = _renderer.BuildShape(key, plants);
        foreach (var p in plants)
        {
            float ground = p.Cell(key).Y - key.Y * VegetationTile.Size;
            tile.Bottom = MathF.Min(tile.Bottom, ground - 1);
            tile.Top = MathF.Max(tile.Top, ground + p.Height * 1.2f + 1);
        }
    }

    private void Drop(VegetationTile key)
    {
        _tiles.Remove(key);
        if (!_filled.Remove(key, out var tile)) return;
        _renderer.Remove(tile.Start, tile.Count, tile.Slot);
        tile.Shape?.Dispose();
    }

    /// <summary>Draws the tiles in the player's view, from where the tree meshes end.</summary>
    public void Draw(in FrameContext frame, Vector3 player, float nearEnd, float nearVertical)
    {
        float radius = Radius;
        if (radius <= nearEnd) return;
        _renderer.Begin();
        foreach (var (key, tile) in _filled)
        {
            if (InReach(key, tile, player, nearEnd, nearVertical, radius) is not var (middle, extents)) continue;
            if (!frame.CullingFrustum.IntersectsBox(middle, extents)) continue;
            _renderer.Draw(tile.Start, tile.Count, middle - player, extents);
        }
        _renderer.End(frame, player, nearEnd, nearVertical, radius, _context.Settings.Lod1Distance);
    }

    // Middle and half size of what a tile draws, unless the meshes cover all of it or it lies beyond the end.
    private static (Vector3 Middle, Vector3 Extents)? InReach(VegetationTile key, Tile tile, Vector3 player, float nearEnd, float nearVertical, float radius)
    {
        const float size = VegetationTile.Size, half = size / 2;
        var center = WorldWrap.NearestImage(new Vector3(key.X * size + half, key.Y * size, key.Z * size + half), player);
        var middle = center + new Vector3(0, (tile.Bottom + tile.Top) / 2, 0);
        var extents = new Vector3(half + CrownReach, (tile.Top - tile.Bottom) / 2, half + CrownReach);
        var away = Vector3.Abs(middle - player);
        var most = away + extents;
        if (MathF.Max(new Vector2(most.X, most.Z).Length(), most.Y * nearVertical) < nearEnd - TreeRenderer.FadeBand) return null;
        return Vector3.Max(away - extents, Vector3.Zero).Length() > radius ? null : (middle, extents);
    }

    /// <summary>Adds the plants beyond the tree meshes to the frame's shadows.</summary>
    public void CastShadows(SunShadows shadows, Vector3 player, float nearEnd, float nearVertical)
    {
        float radius = Math.Min(Radius, shadows.Reach);
        if (radius <= nearEnd) return;
        shadows.StartFarPlants(nearEnd - TreeRenderer.FadeBand / 2);
        foreach (var (key, tile) in _filled)
            if (tile.Shape is { } shape && InReach(key, tile, player, nearEnd, nearVertical, radius) != null)
                shadows.Add(shape, Matrix4x4.Identity, FarPlantRenderer.MiddleOf(key), ShadowKind.FarPlants);
    }

    public void Dispose()
    {
        _forest.RegionChanged -= OnRegionChanged;
        _loader.Clear();
        foreach (var tile in _filled.Values) tile.Shape?.Dispose();
        _renderer.Dispose();
    }
}
