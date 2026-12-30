using System.Collections.Frozen;
using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Vegetation;

/// <summary>One living tree: where it stands, what it is, how grown it is which branches were cut off and which fruit was picked.</summary>
public sealed class Tree
{
    internal Tree(int id, int x, int y, int z, TreeSpecies species, uint seed, float maturity)
    {
        Id = id; X = x; Y = y; Z = z; Species = species; Seed = seed; Maturity = StartMaturity = maturity;
    }

    /// <summary>Unique in this session (not saved).</summary>
    public int Id { get; }
    /// <summary>The block cell the trunk base stands in (on top of the ground block at Y - 1).</summary>
    public int X { get; }
    public int Y { get; }
    public int Z { get; }
    public TreeSpecies Species { get; }
    public uint Seed { get; }
    public float Maturity { get; internal set; }
    /// <summary>How grown it was when it came into this forest.</summary>
    internal float StartMaturity { get; }
    /// <summary>Keys of branches cut off (see <see cref="TreeBranch.Key"/>).</summary>
    public IReadOnlySet<uint> Removed => _removed ?? (IReadOnlySet<uint>)FrozenSet<uint>.Empty;
    // Nearly no tree of some hundred thousand has any, so these come with the first one.
    private HashSet<uint>? _removed;
    private Dictionary<uint, double>? _picked;
    /// <summary>Marks a branch as cut off; false when it already was.</summary>
    internal bool Remove(uint branchKey) => (_removed ??= []).Add(branchKey);
    /// <summary>When it was planted, on the forest's clock; null for trees that grow only near the player.</summary>
    internal double? PlantedAt { get; set; }
    /// <summary>Picked fruits (see <see cref="TreeFruit.Hash"/>) and when they hang there again, on the forest's clock.</summary>
    internal IReadOnlyDictionary<uint, double> Picked => _picked ?? (IReadOnlyDictionary<uint, double>)FrozenDictionary<uint, double>.Empty;
    /// <summary>Marks a fruit as picked until it hangs there again; false when it already was.</summary>
    internal bool Pick(uint fruit, double back) => (_picked ??= []).TryAdd(fruit, back);
    /// <summary>A picked fruit hangs there again; false when it always did.</summary>
    internal bool Regrow(uint fruit) => _picked?.Remove(fruit) == true;
    /// <summary>A copy of the picked fruits' names, for a mesh builder on another thread; null when nothing was picked.</summary>
    public IReadOnlySet<uint>? PickedFruits() => Picked.Count == 0 ? null : Picked.Keys.ToHashSet();
    /// <summary>World position of the trunk base (centre of its cell, at the bottom).</summary>
    public Vector3 Base => new(X + 0.5f, Y, Z + 0.5f);

    private TreeSkeleton? _skeleton;
    private int _skeletonStep = -1;

    /// <summary>Growth stages a skeleton is rebuilt at: often while young, rarely once full grown.</summary>
    public static int Step(float maturity) => maturity < 1 ? (int)(maturity * 80) : 80 + (int)((maturity - 1) * 20);

    /// <summary>Maturity a step stands for (its start; at least the sapling stage).</summary>
    public static float StepMaturity(int step) => step < 80 ? Math.Max(0.01f, step / 80f) : 1 + (step - 80) / 20f;

    /// <summary>
    /// The shape at the current growth step. Replaced (never changed) when the tree grows a step or loses a branch,
    /// so a mesh builder on another thread can keep reading the one it was given.
    /// </summary>
    public TreeSkeleton Skeleton
    {
        get
        {
            int step = Step(Maturity);
            if (_skeleton == null || step != _skeletonStep)
            {
                _skeleton = TreeSkeleton.Grow(Species, Seed, StepMaturity(step), Removed, PickedFruits());
                _skeletonStep = step;
            }
            return _skeleton;
        }
    }

    private Vector3 _tip;
    private int _tipStep = -1;

    /// <summary>
    /// The trunk at the current growth step; uses the full skeleton when it is already built, else it is grown for the
    /// caller and not kept: for every tree around the player that would be more memory than all else about them.
    /// </summary>
    public TreeBranch Trunk
    {
        get
        {
            int step = Step(Maturity);
            return _skeleton != null && step == _skeletonStep ? _skeleton.Trunk : TreeSkeleton.GrowTrunk(Species, Seed, StepMaturity(step)).Trunk;
        }
    }

    /// <summary>The end of the trunk at the current growth step, from <see cref="Base"/>.</summary>
    internal Vector3 Tip
    {
        get
        {
            int step = Step(Maturity);
            if (step != _tipStep) (_tip, _tipStep) = (Trunk.Points[^1], step);
            return _tip;
        }
    }

    /// <summary>
    /// A cheap upper bound of the tree's size without building it: height above the base and horizontal reach of
    /// the crown, for skipping trees a ray cannot touch.
    /// </summary>
    public (float Height, float Reach) RoughBounds()
    {
        float height = Species.Height * (1 + Species.SizeVariation) * TreeGrowth.HeightFactor(Maturity) * 1.15f + 1;
        return (height, height * 0.65f + 1);
    }

    /// <summary>Whether the block under the trunk was seen in loaded terrain; before that, missing ground removes the tree quietly.</summary>
    internal bool Grounded { get; set; }

    /// <summary>Solid blocks above the trunk stop it growing (checked about once a second).</summary>
    public bool Stunted { get; internal set; }

    internal void Invalidate() => _skeleton = null;

    /// <summary>Whether the next <see cref="Skeleton"/> read rebuilds the shape.</summary>
    internal bool SkeletonStale => _skeleton == null || Step(Maturity) != _skeletonStep;
}

/// <summary>A tree hit by an aiming ray: which tree, which branch, how far along the ray.</summary>
public readonly record struct TreeHit(Tree Tree, int Branch, float Distance)
{
    public bool IsTrunk => Branch == 0;
}

/// <summary>What cutting a branch or felling a tree gave: wood volume, leaf clusters, whether the whole tree fell, and the fruit that hung there.</summary>
public readonly record struct TreeCut(float Volume, int Leaves, bool Felled, float Maturity, int Fruits = 0);

/// <summary>
/// Read access to loaded terrain for placing trees: a block, or null when its chunk is not loaded, and which blocks
/// trees grow on and which hold them up.
/// </summary>
public interface IForestTerrain
{
    ushort? BlockIfLoaded(int x, int y, int z);
    bool IsSoil(ushort block);
    bool IsSolid(ushort block);
    bool IsFluid(ushort block);
}

/// <summary>A cube-like part of the forest: 16×16 columns, <see cref="Forest.LayerHeight"/> blocks high.</summary>
public readonly record struct ForestRegion(int X, int Layer, int Z);

/// <summary>
/// The trees of one world. A <see cref="VegetationTile"/> near the player gets the plants the world starts with
/// (<see cref="VegetationGenerator"/>) once; from then on its trees live here, grouped in <see cref="ForestRegion"/>s:
/// those near the player grow on the simulation tick, from sapling to full grown in their species'
/// <see cref="TreeSpecies.GrowMinutes"/>, and fall over when the block under them is removed. Cutting a branch
/// removes it and everything on it; cutting the trunk fells the tree. A tile nobody changed is
/// forgotten when the player is far away, and planted again when they come back. A felled tree stays felled, also after
/// saving (<see cref="ForestStore"/>), because its tile is not planted again. Main thread only.
/// </summary>
public sealed class Forest
{
    public const int RegionSize = 16;
    /// <summary>Height of a region; a <see cref="VegetationTile"/> is a whole number of regions high.</summary>
    public const int LayerHeight = 128;

    internal sealed class Region(ForestRegion key)
    {
        public ForestRegion Key { get; } = key;
        public List<Tree> Trees { get; } = [];
        /// <summary>Changes whenever a tree of this region changes shape, appears or goes.</summary>
        public int Version { get; set; }
        /// <summary>Changes when a tree appears, goes or loses a branch (not when trees only grow a step).</summary>
        public int Shape { get; set; }
        public List<(int X, int Y, int Z)> TrunkCells { get; } = [];
        public bool CellsStale { get; set; } = true;
    }

    private readonly Dictionary<ForestRegion, Region> _regions = new();
    private readonly HashSet<VegetationTile> _planted = new();
    // Tiles that are no longer as the generator makes them, and so never forgotten.
    private readonly HashSet<VegetationTile> _kept = new();
    // Regions within the radius of the last update, nearest first; rebuilt when the player or the set of regions changes.
    private readonly List<Region> _active = [];
    private (ForestRegion Home, float Radius, float Height, int Changes) _activeFor;
    // Counts regions that came or went.
    private int _regionChanges;
    private readonly Func<VegetationTile, IReadOnlyList<GeneratedPlant>?>? _plants;
    private readonly Dictionary<(int X, int Y, int Z), int> _trunkCells = new();
    private readonly IForestTerrain _terrain;
    private readonly Func<int, int, Biome> _biomeAt;
    private int _nextId = 1;
    private float _sinceGroundCheck;

    public IReadOnlyList<TreeSpecies> Species { get; }
    private readonly IReadOnlyList<TreeSpecies> _trees;

    /// <summary>Growth speed multiplier (1 = species' GrowMinutes); tests and debugging raise it.</summary>
    public float GrowthRate { get; set; } = 1;

    /// <summary>Seconds until a picked fruit hangs there again.</summary>
    public const float FruitSeconds = 600;

    /// <summary>
    /// Whether a server keeps what happened to the trees. Planted trees then grow by their age alone, near or far, so
    /// everyone sees them equally grown, and the server says when picked fruit is back.
    /// </summary>
    public bool Shared { get; init; }

    // On a server only a fallback for a picking it never heard of.
    private float RegrowSeconds => Shared ? 2 * FruitSeconds : FruitSeconds;

    // Runs while the world runs, also for trees out of the player's reach.
    private double _clock;

    /// <summary>Trunks thicker than this stop walking bodies (their block cells count as solid).</summary>
    public bool Collision { get; set; } = true;

    /// <param name="plants">The plants a tile starts with, or null while they are still being worked out; without it the forest starts empty.</param>
    public Forest(IReadOnlyList<TreeSpecies> species, Func<int, int, Biome> biomeAt, IForestTerrain terrain,
        Func<VegetationTile, IReadOnlyList<GeneratedPlant>?>? plants = null)
    {
        Species = species;
        _trees = TreePlacement.ToPlant(species);
        _biomeAt = biomeAt;
        _terrain = terrain;
        _plants = plants;
    }

    /// <summary>Raised with a region key when its trees changed (for remeshing).</summary>
    public event Action<ForestRegion>? RegionChanged;
    /// <summary>A tree lost the ground under it (dug out) and was removed; the app lets it fall over.</summary>
    public event Action<Tree>? TreeToppled;

    public int TreeCount => _regions.Values.Sum(r => r.Trees.Count);

    /// <summary>Region of a tree whose trunk base stands in cell (x, y, z).</summary>
    public static ForestRegion RegionOf(int x, int y, int z) =>
        new(WorldWrap.Block(x) >> 4, LayerOf(y), WorldWrap.Block(z) >> 4);

    // By the ground block, like vegetation tiles.
    private static int LayerOf(int y) => (y - 1) >> 7;

    /// <summary>The trees of a region (empty when unknown) and its version.</summary>
    public (IReadOnlyList<Tree> Trees, int Version) RegionTrees(ForestRegion key) =>
        _regions.TryGetValue(key, out var r) ? (r.Trees, r.Version) : ([], 0);

    /// <summary>Counts changes of a region other than growth steps (trees placed, felled, cut, planted).</summary>
    public int RegionShape(ForestRegion key) => _regions.TryGetValue(key, out var r) ? r.Shape : 0;

    /// <summary>Regions with trees within the radius of the last <see cref="Update"/>, nearest first.</summary>
    public IEnumerable<ForestRegion> ActiveRegions => _active.Select(r => r.Key);

    /// <summary>Whether a tile's trees live here; the generated ones no longer count then.</summary>
    public bool IsPlanted(VegetationTile tile) => _planted.Contains(tile);

    /// <summary>The nearest tree that is no young one any more, by the foot of its trunk; null without one so near.</summary>
    public Tree? NearestGrown(Vector3 place, float within)
    {
        const float grown = 0.5f;
        Tree? nearest = null;
        for (int x = (int)MathF.Floor(place.X - within); x < place.X + within + RegionSize; x += RegionSize)
        for (int z = (int)MathF.Floor(place.Z - within); z < place.Z + within + RegionSize; z += RegionSize)
            foreach (var tree in RegionTrees(RegionOf(x, (int)MathF.Floor(place.Y), z)).Trees)
            {
                if (tree.Maturity < grown || Vector3.Distance(tree.Base, place) is var distance && distance >= within) continue;
                (nearest, within) = (tree, distance);
            }
        return nearest;
    }

    /// <summary>The trees of a planted tile as they are now.</summary>
    public IEnumerable<Tree> TreesIn(VegetationTile tile)
    {
        const int regions = VegetationTile.Size / RegionSize, layers = VegetationTile.Size / LayerHeight;
        for (int x = 0; x < regions; x++)
        for (int z = 0; z < regions; z++)
        for (int l = 0; l < layers; l++)
            if (_regions.TryGetValue(new(tile.X * regions + x, tile.Y * layers + l, tile.Z * regions + z), out var region))
                foreach (var tree in region.Trees) yield return tree;
    }

    /// <summary>Whether other players changed trees this forest has not planted yet.</summary>
    public bool HasPendingCuts => _pendingCuts.Count > 0;

    /// <summary>Whether another player already felled the plant at this place, which this forest has not planted yet.</summary>
    public bool IsFelledElsewhere(int x, int y, int z) => _pendingCuts.TryGetValue((x, y, z), out var cuts) && cuts.Contains(0);

    /// <summary>
    /// Plants the tiles around <paramref name="center"/> (within <paramref name="radius"/> blocks horizontally and
    /// <paramref name="height"/> up and down), grows the trees there by <paramref name="seconds"/> and removes trees
    /// that lost their ground. Call on the tick.
    /// </summary>
    public void Update(Vector3 center, float radius, float height, float seconds)
    {
        int cx = (int)MathF.Floor(center.X), cy = (int)MathF.Floor(center.Y), cz = (int)MathF.Floor(center.Z);
        _sinceGroundCheck += seconds;
        _clock += seconds * GrowthRate;
        bool checkGround = _sinceGroundCheck >= 1f;
        if (checkGround) _sinceGroundCheck = 0;
        RetryPlants(seconds);
        PlantAround(cx, cy, cz, (int)radius, (int)height);
        if (checkGround) ForgetFar(cx, cy, cz, (int)radius, (int)height);
        RefreshActive(RegionOf(cx, cy, cz), radius, height);
        foreach (var region in _active)
        {
            Grow(region, seconds);
            if (!checkGround) continue;
            CheckGround(region);
            RegrowFruit(region);
        }
        // Trunk collision only matters near the player; it needs the skeletons, so far regions wait.
        foreach (var region in _active)
        {
            if (Math.Max(Delta(region.Key.X, _activeFor.Home.X), Delta(region.Key.Z, _activeFor.Home.Z)) > 2) continue;
            if (region.CellsStale) RefreshTrunkCells(region);
        }
    }

    private void PlantAround(int cx, int cy, int cz, int radius, int height)
    {
        if (_plants is null) return;
        const int size = VegetationTile.Size;
        int bottom = VegetationTile.Of(0, cy - height, 0).Y, top = VegetationTile.Of(0, cy + height, 0).Y;
        for (int dx = -radius; dx < radius + size; dx += size)
        for (int dz = -radius; dz < radius + size; dz += size)
        for (int y = bottom; y <= top; y++)
        {
            var tile = VegetationTile.Of(cx + Math.Min(dx, radius), 0, cz + Math.Min(dz, radius)) with { Y = y };
            if (_planted.Contains(tile) || _plants(tile) is not { } plants) continue;
            _planted.Add(tile);
            foreach (var p in plants) Place(p);
        }
    }

    /// <summary>Tiles this many blocks beyond the planted ones are forgotten, so that nobody at the edge plants them over and over.</summary>
    private const int ForgetMargin = VegetationTile.Size / 2;
    /// <summary>Growth that may be lost: about three minutes beside a sapling that needs half an hour. Where players stay longer the trees are kept.</summary>
    private const float ForgottenGrowth = 0.1f;

    // Without this the trees of everywhere a player has been would fill the memory and the saved file. The generator
    // makes the same ones again, so only tiles somebody changed stay.
    private void ForgetFar(int cx, int cy, int cz, int radius, int height)
    {
        if (_plants is null) return;
        const int size = VegetationTile.Size, regions = size / RegionSize, layers = size / LayerHeight;
        foreach (var tile in _planted)
        {
            if (_kept.Contains(tile)) continue;
            if (Beyond(tile.X, cx) <= radius + ForgetMargin && Beyond(tile.Z, cz) <= radius + ForgetMargin
                && Math.Max(tile.Y * size - cy, cy - (tile.Y + 1) * size) <= height + ForgetMargin) continue;
            _planted.Remove(tile);
            for (int x = 0; x < regions; x++)
            for (int z = 0; z < regions; z++)
            for (int l = 0; l < layers; l++)
            {
                if (!_regions.Remove(new(tile.X * regions + x, tile.Y * layers + l, tile.Z * regions + z), out var region)) continue;
                RemoveTrunkCells(region);
                _regionChanges++;
            }
        }

        // Blocks between a tile and the player along one axis, around the world where it wraps.
        static int Beyond(int tile, int at) => Math.Abs(WorldWrap.Block(tile * size + size / 2 - at)) - size / 2;
    }

    private void Keep(Tree tree) => _kept.Add(VegetationTile.Of(tree.X, tree.Y - 1, tree.Z));

    private void Place(in GeneratedPlant p)
    {
        // A sapling set there before the tile was planted, or a tree of a world saved before tiles existed.
        foreach (var near in Nearby(p.X, p.Y, p.Z, 0)) return;
        if (_oldDecided.Count > 0 && WasDecided(p)) return;
        AddTree(new Tree(_nextId++, p.X, p.Y, p.Z, p.Species, p.Seed, p.Maturity));
    }

    private void RefreshActive(ForestRegion home, float radius, float height)
    {
        var now = (home, radius, height, _regionChanges);
        if (_activeFor == now) return;
        _activeFor = now;
        _active.Clear();
        int regions = (int)MathF.Ceiling(radius / RegionSize), layers = (int)MathF.Ceiling(height / LayerHeight);
        foreach (var region in _regions.Values)
            if (Delta(region.Key.X, home.X) <= regions && Delta(region.Key.Z, home.Z) <= regions && Math.Abs(region.Key.Layer - home.Layer) <= layers)
                _active.Add(region);
        _active.Sort((a, b) => Distance(a).CompareTo(Distance(b)));

        int Distance(Region r) => Math.Max(Delta(r.Key.X, home.X), Delta(r.Key.Z, home.Z));
    }

    // Distance in regions, around the world where it wraps.
    private static int Delta(int a, int b) => Math.Abs(WorldWrap.Block((a - b) * RegionSize)) / RegionSize;

    private void AddTree(Tree tree)
    {
        if (_pendingCuts.Remove((tree.X, tree.Y, tree.Z), out var cuts))
        {
            Keep(tree);
            if (cuts.Contains(0)) return; // Felled elsewhere before this world placed it.
            foreach (uint key in cuts) tree.Remove(key);
        }
        if (_pendingPicks.Remove((tree.X, tree.Y, tree.Z), out var picks))
        {
            Keep(tree);
            foreach (uint fruit in picks) tree.Pick(fruit, _clock + RegrowSeconds);
        }
        var place = RegionOf(tree.X, tree.Y, tree.Z);
        if (!_regions.TryGetValue(place, out var region))
        {
            _regions[place] = region = new Region(place);
            _regionChanges++;
        }
        region.Trees.Add(tree);
        Changed(region);
    }

    // Cuts made by other players on trees this forest has not placed yet, by base cell.
    private readonly Dictionary<(int X, int Y, int Z), HashSet<uint>> _pendingCuts = new();
    // The same for fruit they picked.
    private readonly Dictionary<(int X, int Y, int Z), HashSet<uint>> _pendingPicks = new();
    // Saplings other players planted where the terrain was not loaded yet.
    private readonly Dictionary<(int X, int Y, int Z), PendingPlant> _pendingPlants = new();

    private sealed record PendingPlant(uint Roll, double PlantedAt)
    {
        /// <summary>Branches cut off the planted tree since; the pending cuts are those of the tree before it.</summary>
        public HashSet<uint> Cuts { get; } = [];
    }

    private float _sincePlantRetry;

    /// <summary>
    /// Applies a cut another player made (multiplayer): the branch with <paramref name="branchKey"/> of the tree
    /// standing in cell (x, y, z), or the whole tree for key 0. Returns the felled tree (for its falling animation) or
    /// null. A tree this world has not placed yet gets the cut when it is placed. Cutting twice changes nothing.
    /// </summary>
    public Tree? ApplyCut(int x, int y, int z, uint branchKey)
    {
        x = WorldWrap.Block(x); z = WorldWrap.Block(z);
        var tree = Nearby(x, y, z, 0).FirstOrDefault();
        if (tree == null)
        {
            if (_pendingPlants.TryGetValue((x, y, z), out var plant))
            {
                if (branchKey == 0) _pendingPlants.Remove((x, y, z));
                else plant.Cuts.Add(branchKey);
                return null;
            }
            if (!_pendingCuts.TryGetValue((x, y, z), out var set)) _pendingCuts[(x, y, z)] = set = new();
            set.Add(branchKey);
            RegionChanged?.Invoke(RegionOf(x, y, z)); // Distant copies of the tree go too.
            return null;
        }
        var region = RegionOfTree(tree);
        Keep(tree);
        if (branchKey == 0)
        {
            region?.Trees.Remove(tree);
            if (region != null) Changed(region);
            return tree;
        }
        if (!tree.Remove(branchKey)) return null;
        tree.Invalidate();
        if (region != null) Changed(region);
        return null;
    }

    /// <summary>
    /// Takes the fruit named <paramref name="fruit"/> (<see cref="TreeFruit.Hash"/>) off a tree; it grows back after
    /// <see cref="FruitSeconds"/>. False when it was picked before.
    /// </summary>
    public bool Pick(Tree tree, uint fruit)
    {
        if (!tree.Pick(fruit, _clock + RegrowSeconds)) return false;
        Keep(tree);
        FruitChanged(tree);
        return true;
    }

    /// <summary>
    /// Applies fruit another player picked (multiplayer), or that hangs there again when <paramref name="back"/> is set,
    /// on the tree in cell (x, y, z). A tree this world has not placed yet gets it when it is placed.
    /// </summary>
    public void ApplyPick(int x, int y, int z, uint fruit, bool back)
    {
        x = WorldWrap.Block(x); z = WorldWrap.Block(z);
        if (Nearby(x, y, z, 0).FirstOrDefault() is { } tree)
        {
            if (!back) Pick(tree, fruit);
            else if (tree.Regrow(fruit)) FruitChanged(tree);
            return;
        }
        if (_pendingPicks.TryGetValue((x, y, z), out var picks))
        {
            if (back) picks.Remove(fruit); else picks.Add(fruit);
            if (picks.Count == 0) _pendingPicks.Remove((x, y, z));
        }
        else if (!back) _pendingPicks[(x, y, z)] = [fruit];
    }

    private void FruitChanged(Tree tree)
    {
        tree.Invalidate();
        if (RegionOfTree(tree) is { } region) Changed(region);
    }

    private void RegrowFruit(Region region)
    {
        foreach (var tree in region.Trees)
        {
            if (tree.Picked.Count == 0) continue;
            var ripe = tree.Picked.Where(p => p.Value <= _clock).Select(p => p.Key).ToList();
            foreach (uint fruit in ripe) tree.Regrow(fruit);
            if (ripe.Count > 0) FruitChanged(tree);
        }
    }

    /// <summary>Seconds until each picked fruit of a tree is back, for saving.</summary>
    internal IEnumerable<(uint Fruit, float Seconds)> PickedToSave(Tree tree) => tree.Picked.Select(p => (p.Key, (float)Math.Max(0, p.Value - _clock)));

    /// <summary>
    /// Applies a sapling another player planted (multiplayer). Nothing happens when a tree already stands there (the
    /// planter's own echo); where the ground is not loaded yet it is tried again later.
    /// </summary>
    public void ApplyPlant(int x, int y, int z, uint roll)
    {
        x = WorldWrap.Block(x); z = WorldWrap.Block(z);
        if (Nearby(x, y, z, 0).Any()) return;
        if (_terrain.BlockIfLoaded(x, y - 1, z) == null) _pendingPlants[(x, y, z)] = new(roll, _clock);
        else Plant(x, y, z, roll);
    }

    /// <summary>Applies how long ago the tree in cell (x, y, z) was planted, for a player who was not there (multiplayer).</summary>
    public void ApplyAge(int x, int y, int z, uint seconds)
    {
        x = WorldWrap.Block(x); z = WorldWrap.Block(z);
        if (Nearby(x, y, z, 0).FirstOrDefault() is { } tree) tree.PlantedAt = _clock - seconds;
        else if (_pendingPlants.TryGetValue((x, y, z), out var plant))
        {
            var older = plant with { PlantedAt = _clock - seconds };
            _pendingPlants[(x, y, z)] = older;
        }
    }

    private void RetryPlants(float seconds)
    {
        if (_pendingPlants.Count == 0 || (_sincePlantRetry += seconds) < 1) return;
        _sincePlantRetry = 0;
        foreach (var (cell, plant) in _pendingPlants.Where(p => _terrain.BlockIfLoaded(p.Key.X, p.Key.Y - 1, p.Key.Z) != null).ToList())
        {
            _pendingPlants.Remove(cell);
            if (Nearby(cell.X, cell.Y, cell.Z, 0).Any() || !Plant(cell.X, cell.Y, cell.Z, plant.Roll)) continue;
            var tree = Nearby(cell.X, cell.Y, cell.Z, 0).First();
            tree.PlantedAt = plant.PlantedAt;
            foreach (uint key in plant.Cuts) tree.Remove(key);
            tree.Invalidate();
        }
    }

    private void Changed(Region region, bool growthOnly = false)
    {
        region.Version++;
        if (!growthOnly) region.Shape++;
        region.CellsStale = true;
        RegionChanged?.Invoke(region.Key);
    }

    private void Grow(Region region, float seconds)
    {
        if (seconds <= 0 || region.Trees.Count == 0) return;
        bool changed = false;
        foreach (var tree in region.Trees)
        {
            if (tree.Maturity >= TreeGrowth.MaxMaturity || tree.Stunted) continue;
            float rate = seconds * GrowthRate / (tree.Species.GrowMinutes * 60);
            if (tree.Maturity >= 1) rate *= TreeGrowth.OldGrowth;
            int before = Tree.Step(tree.Maturity);
            tree.Maturity = tree.PlantedAt is { } planted
                ? TreeGrowth.MaturityAfter(tree.Species, _clock - planted)
                : Math.Min(TreeGrowth.MaxMaturity, tree.Maturity + rate);
            if (Tree.Step(tree.Maturity) != before) changed = true;
            if (tree.Maturity - tree.StartMaturity > ForgottenGrowth) Keep(tree);
        }
        if (changed) Changed(region, growthOnly: true);
    }

    private void CheckGround(Region region)
    {
        for (int i = region.Trees.Count - 1; i >= 0; i--)
        {
            var tree = region.Trees[i];
            if (_terrain.BlockIfLoaded(tree.X, tree.Y - 1, tree.Z) is { } below)
            {
                // The generated plants know nothing of edits: where the ground was dug away or built over before the
                // tree was planted, there never was one, so nothing falls.
                bool buried = !tree.Grounded && _terrain.BlockIfLoaded(tree.X, tree.Y, tree.Z) is { } at && _terrain.IsSolid(at);
                if (buried || !_terrain.IsSolid(below))
                {
                    region.Trees.RemoveAt(i);
                    Changed(region);
                    if (tree.Grounded)
                    {
                        Keep(tree);
                        TreeToppled?.Invoke(tree);
                    }
                    continue;
                }
                tree.Grounded = true;
            }
            // A tree whose tip reaches a solid block (a roof, an overhang) stops growing until it is cleared.
            if (tree.Maturity < TreeGrowth.MaxMaturity)
            {
                var tip = tree.Base + tree.Tip;
                int tipY = (int)MathF.Floor(tip.Y);
                bool blocked = false;
                for (int y = tree.Y + 1; y <= tipY + 1 && !blocked; y++)
                    blocked = _terrain.BlockIfLoaded(tree.X, y, tree.Z) is { } b && _terrain.IsSolid(b);
                tree.Stunted = blocked;
            }
        }
    }

    private void RemoveTrunkCells(Region region)
    {
        foreach (var cell in region.TrunkCells)
            if (_trunkCells.TryGetValue(cell, out int count)) { if (count <= 1) _trunkCells.Remove(cell); else _trunkCells[cell] = count - 1; }
        region.TrunkCells.Clear();
    }

    private void RefreshTrunkCells(Region region)
    {
        RemoveTrunkCells(region);
        foreach (var tree in region.Trees)
        {
            var seen = new HashSet<(int, int, int)>();
            foreach (var p in TreeSkeleton.TrunkCollisionPoints(tree.Trunk))
            {
                var w = tree.Base + p;
                var cell = (WorldWrap.Block((int)MathF.Floor(w.X)), (int)MathF.Floor(w.Y), WorldWrap.Block((int)MathF.Floor(w.Z)));
                if (seen.Add(cell)) region.TrunkCells.Add(cell);
            }
        }
        foreach (var cell in region.TrunkCells) _trunkCells[cell] = _trunkCells.GetValueOrDefault(cell) + 1;
        region.CellsStale = false;
    }

    /// <summary>Whether a block cell holds a trunk thick enough to stop walking bodies.</summary>
    public bool IsTrunkCell(int x, int y, int z) => Collision && _trunkCells.Count > 0 && _trunkCells.ContainsKey((WorldWrap.Block(x), y, WorldWrap.Block(z)));

    /// <summary>The nearest tree part along a ray from <paramref name="origin"/> (unit <paramref name="direction"/>).</summary>
    public TreeHit? Raycast(Vector3 origin, Vector3 direction, float maxDistance)
    {
        TreeHit? best = null;
        int minX = (int)MathF.Floor(MathF.Min(origin.X, origin.X + direction.X * maxDistance)) - 12;
        int maxX = (int)MathF.Floor(MathF.Max(origin.X, origin.X + direction.X * maxDistance)) + 12;
        int minZ = (int)MathF.Floor(MathF.Min(origin.Z, origin.Z + direction.Z * maxDistance)) - 12;
        int maxZ = (int)MathF.Floor(MathF.Max(origin.Z, origin.Z + direction.Z * maxDistance)) + 12;
        // A tree reaches up from its base, never down.
        int minLayer = LayerOf((int)MathF.Floor(MathF.Min(origin.Y, origin.Y + direction.Y * maxDistance)) - 60);
        int maxLayer = LayerOf((int)MathF.Floor(MathF.Max(origin.Y, origin.Y + direction.Y * maxDistance)) + 2);
        var seen = new HashSet<ForestRegion>();
        for (int x = minX; x <= maxX + RegionSize; x += RegionSize)
        for (int z = minZ; z <= maxZ + RegionSize; z += RegionSize)
        for (int layer = minLayer; layer <= maxLayer; layer++)
        {
            var key = RegionOf(Math.Min(x, maxX), 0, Math.Min(z, maxZ)) with { Layer = layer };
            if (!seen.Add(key) || !_regions.TryGetValue(key, out var region)) continue;
            foreach (var tree in region.Trees)
            {
                var basePos = WorldWrap.NearestImage(tree.Base, origin);
                if (!MayHit(tree, basePos, origin, direction, best?.Distance ?? maxDistance)) continue;
                if (tree.Skeleton.Raycast(origin - basePos, direction, best?.Distance ?? maxDistance, out float distance, out int branch))
                    best = new TreeHit(tree, branch, distance);
            }
        }
        return best;
    }

    // Rough test against the tree's bounding cylinder, so trees the ray passes far from never build their skeleton.
    private static bool MayHit(Tree tree, Vector3 basePos, Vector3 origin, Vector3 direction, float maxDistance)
    {
        var (height, reach) = tree.RoughBounds();
        var end = origin + direction * maxDistance;
        if (MathF.Max(origin.Y, end.Y) < basePos.Y - 1 || MathF.Min(origin.Y, end.Y) > basePos.Y + height) return false;
        var a = new Vector2(origin.X - basePos.X, origin.Z - basePos.Z);
        var d = new Vector2(end.X - origin.X, end.Z - origin.Z);
        float t = d.LengthSquared() > 1e-8f ? Math.Clamp(-Vector2.Dot(a, d) / d.LengthSquared(), 0, 1) : 0;
        return (a + d * t).Length() <= reach;
    }

    /// <summary>
    /// Cuts the hit branch off (with everything on it), or fells the tree when the trunk was hit. Returns what came off.
    /// </summary>
    public TreeCut Cut(TreeHit hit)
    {
        var tree = hit.Tree;
        var skeleton = tree.Skeleton;
        if (hit.Branch < 0 || hit.Branch >= skeleton.Branches.Count) return default;
        var (volume, leaves, fruits) = skeleton.Subtree(hit.Branch);
        var region = RegionOfTree(tree);
        Keep(tree);
        if (hit.Branch == 0)
        {
            region?.Trees.Remove(tree);
            if (region != null) Changed(region);
            return new TreeCut(volume, leaves, true, tree.Maturity, fruits);
        }
        tree.Remove(skeleton.Branches[hit.Branch].Key);
        tree.Invalidate();
        if (region != null) Changed(region);
        return new TreeCut(volume, leaves, false, tree.Maturity, fruits);
    }

    /// <summary>Takes away the trees that stand in a box of blocks (canonical coordinates, last ones included): someone cleared the ground. Nothing falls.</summary>
    public void RemoveIn(int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
    {
        for (int x = minX >> 4; x <= maxX >> 4; x++)
        for (int z = minZ >> 4; z <= maxZ >> 4; z++)
        for (int layer = LayerOf(minY); layer <= LayerOf(maxY); layer++)
            if (_regions.TryGetValue(RegionOf(x * RegionSize, 0, z * RegionSize) with { Layer = layer }, out var region)
                && region.Trees.RemoveAll(tree => WorldWrap.Block(tree.X - minX) is >= 0 and var dx && dx <= maxX - minX
                    && WorldWrap.Block(tree.Z - minZ) is >= 0 and var dz && dz <= maxZ - minZ && tree.Y >= minY && tree.Y <= maxY) > 0)
                Changed(region);
    }

    private Region? RegionOfTree(Tree tree) => _regions.GetValueOrDefault(RegionOf(tree.X, tree.Y, tree.Z));

    /// <summary>A roll for <see cref="Plant"/> that gives a tree with this fruit at a column; null when none grows there.</summary>
    public uint? RollFor(string fruit, int x, int z, Random random) => TreePlacement.RollFor(fruit, _biomeAt(x, z), _trees, random);

    /// <summary>
    /// Plants a sapling standing in cell (x, y, z) on the block below; the species follows the biome. False when the
    /// block below is no soil or a tree already stands within a block and a half.
    /// </summary>
    public bool Plant(int x, int y, int z, uint roll, float maturity = 0)
    {
        if (_terrain.BlockIfLoaded(x, y - 1, z) is not { } below || !_terrain.IsSoil(below)) return false;
        if (TreePlacement.Planted(_biomeAt(x, z), _trees, x, y, z, roll, maturity) is not { } p) return false;
        foreach (var nearby in Nearby(x, y, z, 1)) return false;
        _pendingCuts.Remove((WorldWrap.Block(x), y, WorldWrap.Block(z))); // A new tree, not the one cut there before.
        var tree = new Tree(_nextId++, p.X, p.Y, p.Z, p.Species, p.Seed, p.Maturity) { Grounded = true, PlantedAt = Shared ? _clock : null };
        Keep(tree);
        AddTree(tree);
        return true;
    }

    /// <summary>Trees whose base is within <paramref name="blocks"/> columns of (x, z) and stands at <paramref name="y"/>, give or take <paramref name="slope"/> blocks.</summary>
    public IEnumerable<Tree> Nearby(int x, int y, int z, int blocks, int slope = 4)
    {
        var seen = new HashSet<ForestRegion>();
        for (int dx = -blocks; dx < blocks + RegionSize; dx += RegionSize)
        for (int dz = -blocks; dz < blocks + RegionSize; dz += RegionSize)
        for (int layer = LayerOf(y - slope); layer <= LayerOf(y + slope); layer++)
        {
            var key = RegionOf(x + Math.Min(dx, blocks), 0, z + Math.Min(dz, blocks)) with { Layer = layer };
            if (!seen.Add(key) || !_regions.TryGetValue(key, out var region)) continue;
            foreach (var tree in region.Trees)
                if (Math.Abs(WorldWrap.Block(tree.X - x)) <= blocks && Math.Abs(WorldWrap.Block(tree.Z - z)) <= blocks && Math.Abs(tree.Y - y) <= slope)
                    yield return tree;
        }
    }

    /// <summary>Forgets every tree, so the forest is planted again (the terrain itself was replaced).</summary>
    public void Clear()
    {
        _regions.Clear();
        _planted.Clear();
        _kept.Clear();
        _regionChanges++;
        _oldDecided.Clear();
        _trunkCells.Clear();
        _active.Clear();
        _activeFor = default;
    }

    // ---- saving ----

    internal IEnumerable<Region> RegionsToSave => _regions.Values.Where(r => r.Trees.Count > 0);
    internal IReadOnlyCollection<VegetationTile> PlantedTiles => _planted;
    internal IReadOnlyDictionary<(int X, int Z), int> OldDecided => _oldDecided;

    internal void Restore(IEnumerable<VegetationTile> planted, IEnumerable<((int X, int Z) Region, int Cells)> oldDecided,
        IEnumerable<(int X, int Y, int Z, string Species, uint Seed, float Maturity, uint[] Removed, (uint Fruit, float Seconds)[] Picked)> trees)
    {
        _planted.UnionWith(planted);
        foreach (var (region, cells) in oldDecided) _oldDecided[region] = cells;
        foreach (var t in trees)
        {
            var species = Species.FirstOrDefault(s => s.Name == t.Species);
            if (species == null) continue;
            var tree = new Tree(_nextId++, t.X, t.Y, t.Z, species, t.Seed, t.Maturity);
            foreach (uint key in t.Removed) tree.Remove(key);
            foreach (var (fruit, seconds) in t.Picked) tree.Pick(fruit, _clock + seconds);
            AddTree(tree);
            Keep(tree);
        }
        // The file does not say what somebody changed.
        _kept.UnionWith(_planted);
    }

    // Placement cells decided by saves from before vegetation tiles, one bit per cell of a 16×16 column: 2×2 tree cells,
    // then 4×4 shrub cells. Such a cell had its tree at one height only, and a missing one was felled (or never grew).
    private readonly Dictionary<(int X, int Z), int> _oldDecided = new();

    private bool WasDecided(in GeneratedPlant p)
    {
        if (!_oldDecided.TryGetValue((p.X >> 4, p.Z >> 4), out int cells)) return false;
        bool shrub = p.Species.Layer == TreeLayer.Shrub;
        int size = shrub ? TreePlacement.ShrubCellSize : TreePlacement.CellSize, perRegion = RegionSize / size;
        int cellX = (p.X & 15) / size, cellZ = (p.Z & 15) / size;
        if ((cells >> ((shrub ? 4 : 0) + cellZ * perRegion + cellX) & 1) == 0) return false;
        // The old tree of this cell stands on another island: this one was never decided.
        for (int layer = -8; layer <= 32; layer++)
            if (_regions.TryGetValue(new(p.X >> 4, layer, p.Z >> 4), out var region))
                foreach (var tree in region.Trees)
                    if (tree.X == p.X && tree.Z == p.Z) return false;
        return true;
    }
}
