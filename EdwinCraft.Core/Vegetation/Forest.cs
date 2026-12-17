using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Vegetation;

/// <summary>One living tree: where it stands, what it is, how grown it is and which branches were cut off.</summary>
public sealed class Tree
{
    internal Tree(int id, int x, int y, int z, TreeSpecies species, uint seed, float maturity)
    {
        Id = id; X = x; Y = y; Z = z; Species = species; Seed = seed; Maturity = maturity;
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
    /// <summary>Keys of branches cut off (see <see cref="TreeBranch.Key"/>).</summary>
    public HashSet<uint> Removed { get; } = [];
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
                _skeleton = TreeSkeleton.Grow(Species, Seed, StepMaturity(step), Removed);
                _skeletonStep = step;
            }
            return _skeleton;
        }
    }

    private TreeSkeleton? _trunk;
    private int _trunkStep = -1;

    /// <summary>The trunk at the current growth step; uses the full skeleton when it is already built.</summary>
    public TreeBranch Trunk
    {
        get
        {
            int step = Step(Maturity);
            if (_skeleton != null && step == _skeletonStep) return _skeleton.Trunk;
            if (_trunk == null || step != _trunkStep)
            {
                _trunk = TreeSkeleton.GrowTrunk(Species, Seed, StepMaturity(step));
                _trunkStep = step;
            }
            return _trunk.Trunk;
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

/// <summary>What cutting a branch or felling a tree gave: wood volume, leaf clusters, and whether the whole tree fell.</summary>
public readonly record struct TreeCut(float Volume, int Leaves, bool Felled, float Maturity);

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

/// <summary>
/// The trees of one world. They are placed by <see cref="TreePlacement"/> (cells of 8×8 blocks) once the terrain under
/// a cell is loaded, standing on the highest soil block with air above; then they live in regions of 16×16 columns
/// (a chunk column). Trees in regions near the player grow on the simulation tick, from sapling to full grown in their
/// species' <see cref="TreeSpecies.GrowMinutes"/>, and fall over when the block under them is removed. Cutting a branch
/// removes it and everything on it; cutting the trunk fells the tree. Regions remember which cells were decided, so a
/// felled tree stays felled after saving (<see cref="ForestStore"/>). Main thread only.
/// </summary>
public sealed class Forest
{
    public const int RegionSize = 16;
    private const int CellsPerRegion = RegionSize / TreePlacement.CellSize;

    internal sealed class Region(int x, int z)
    {
        public int X { get; } = x;
        public int Z { get; } = z;
        public List<Tree> Trees { get; } = [];
        /// <summary>Bit per placement cell (row-major, CellsPerRegion²) already decided (tree placed, or none possible).</summary>
        public int Decided { get; set; }
        /// <summary>Changes whenever a tree of this region changes shape, appears or goes.</summary>
        public int Version { get; set; }
        /// <summary>Changes when a tree appears, goes or loses a branch (not when trees only grow a step).</summary>
        public int Shape { get; set; }
        public List<(int X, int Y, int Z)> TrunkCells { get; } = [];
        public bool CellsStale { get; set; } = true;
    }

    private readonly Dictionary<(int X, int Z), Region> _regions = new();
    private readonly Dictionary<(int X, int Y, int Z), int> _trunkCells = new();
    private readonly IForestTerrain _terrain;
    private readonly Func<int, int, Biome> _biomeAt;
    private readonly int _seed;
    private int _nextId = 1;
    private float _sinceGroundCheck;

    public IReadOnlyList<TreeSpecies> Species { get; }
    private readonly TreeSpecies[] _trees, _shrubs;
    private const int ShrubCellsPerRegion = RegionSize / TreePlacement.ShrubCellSize;
    private const int TreeBits = CellsPerRegion * CellsPerRegion;
    // Decided bits: tree cells first, then the shrub cells.
    private const int AllDecided = (1 << TreeBits + ShrubCellsPerRegion * ShrubCellsPerRegion) - 1;

    /// <summary>Growth speed multiplier (1 = species' GrowMinutes); tests and debugging raise it.</summary>
    public float GrowthRate { get; set; } = 1;

    /// <summary>Trunks thicker than this stop walking bodies (their block cells count as solid).</summary>
    public bool Collision { get; set; } = true;

    public Forest(IReadOnlyList<TreeSpecies> species, int seed, Func<int, int, Biome> biomeAt, IForestTerrain terrain)
    {
        Species = species;
        _trees = species.Where(s => s.Layer == TreeLayer.Tree).ToArray();
        _shrubs = species.Where(s => s.Layer == TreeLayer.Shrub).ToArray();
        _seed = seed;
        _biomeAt = biomeAt;
        _terrain = terrain;
    }

    /// <summary>Raised with a region key when its trees changed (for remeshing).</summary>
    public event Action<(int X, int Z)>? RegionChanged;
    /// <summary>A tree lost the ground under it (dug out) and was removed; the app lets it fall over.</summary>
    public event Action<Tree>? TreeToppled;

    public int TreeCount => _regions.Values.Sum(r => r.Trees.Count);

    /// <summary>Region key holding a block column.</summary>
    public static (int X, int Z) RegionOf(int x, int z) =>
        ((int)MathF.Floor(WorldWrap.Block(x) / (float)RegionSize), (int)MathF.Floor(WorldWrap.Block(z) / (float)RegionSize));

    /// <summary>The trees of a region (empty when unknown) and its version.</summary>
    public (IReadOnlyList<Tree> Trees, int Version) RegionTrees((int X, int Z) key) =>
        _regions.TryGetValue(key, out var r) ? (r.Trees, r.Version) : ([], 0);

    /// <summary>Counts changes of a region other than growth steps (trees placed, felled, cut, planted).</summary>
    public int RegionShape((int X, int Z) key) => _regions.TryGetValue(key, out var r) ? r.Shape : 0;

    /// <summary>Every known region key.</summary>
    public IEnumerable<(int X, int Z)> RegionKeys => _regions.Keys;

    /// <summary>
    /// Places trees in loaded cells around <paramref name="center"/> (within <paramref name="radius"/> blocks), grows
    /// the trees there by <paramref name="seconds"/> and removes trees that lost their ground. Call on the tick.
    /// </summary>
    public void Update(Vector3 center, float radius, float seconds, int placementBudget = 96)
    {
        int cx = (int)MathF.Floor(center.X), cy = (int)MathF.Floor(center.Y), cz = (int)MathF.Floor(center.Z);
        int regions = (int)MathF.Ceiling(radius / RegionSize);
        var home = RegionOf(cx, cz);
        _sinceGroundCheck += seconds;
        bool checkGround = _sinceGroundCheck >= 1f;
        if (checkGround) _sinceGroundCheck = 0;
        RetryPlants(seconds);
        // Nearest regions first, so trees appear around the player before far away.
        for (int ring = 0; ring <= regions; ring++)
        for (int dz = -ring; dz <= ring; dz++)
        for (int dx = -ring; dx <= ring; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
            var key = Canonical(home.X + dx, home.Z + dz);
            if (!_regions.TryGetValue(key, out var region)) _regions[key] = region = new Region(key.X, key.Z);
            if (region.Decided != AllDecided && placementBudget > 0)
                placementBudget -= Place(region, cy);
            Grow(region, seconds);
            if (checkGround) CheckGround(region);
            // Trunk collision only matters near the player; it needs the skeletons, so far regions wait.
            if (region.CellsStale && ring <= 2) RefreshTrunkCells(region);
        }
    }

    private static (int X, int Z) Canonical(int rx, int rz)
    {
        if (!WorldWrap.Enabled) return (rx, rz);
        return RegionOf(rx * RegionSize, rz * RegionSize);
    }

    // Decides the cells of a region whose ground is loaded; returns how many it looked at.
    private int Place(Region region, int aroundY)
    {
        int looked = 0;
        for (int i = 0; i < CellsPerRegion * CellsPerRegion; i++)
        {
            if ((region.Decided & 1 << i) != 0) continue;
            int cellX = region.X * CellsPerRegion + i % CellsPerRegion;
            int cellZ = region.Z * CellsPerRegion + i / CellsPerRegion;
            looked++;
            TryPlace(region, i, TreePlacement.InCell(_seed, cellX, cellZ, _biomeAt, _trees), aroundY);
        }
        for (int i = 0; i < ShrubCellsPerRegion * ShrubCellsPerRegion; i++)
        {
            int bit = TreeBits + i;
            if ((region.Decided & 1 << bit) != 0) continue;
            int cellX = region.X * ShrubCellsPerRegion + i % ShrubCellsPerRegion;
            int cellZ = region.Z * ShrubCellsPerRegion + i / ShrubCellsPerRegion;
            looked++;
            TryPlace(region, bit, TreePlacement.ShrubInCell(_seed, cellX, cellZ, _biomeAt, _shrubs, _trees), aroundY);
        }
        return looked;
    }

    private void TryPlace(Region region, int bit, TreeCandidate? found, int aroundY)
    {
        if (found is not { } candidate)
        {
            region.Decided |= 1 << bit;
            return;
        }
        switch (FindGround(candidate.X, candidate.Z, aroundY, out int groundY))
        {
            case Ground.Unknown: return;
            case Ground.None: region.Decided |= 1 << bit; return;
        }
        region.Decided |= 1 << bit;
        AddTree(region, new Tree(_nextId++, candidate.X, groundY + 1, candidate.Z, candidate.Species, candidate.Seed, candidate.Maturity));
    }

    internal enum Ground { Unknown, None, Found }

    /// <summary>Looks for the highest soil block with three air blocks above in the loaded terrain of a column.</summary>
    internal Ground FindGround(int x, int z, int aroundY, out int groundY, int range = 96)
    {
        groundY = 0;
        int air = 0;
        bool loadedAbove = false, gapAbove = false;
        for (int y = aroundY + range; y >= aroundY - range; y--)
        {
            ushort? block = _terrain.BlockIfLoaded(x, y, z);
            if (block is not { } b)
            {
                // Unloaded: what is above the next loaded block is unknown, skip down to the next chunk.
                air = 0;
                loadedAbove = false;
                gapAbove = true;
                y = (int)MathF.Floor(y / 16f) * 16;
                continue;
            }
            if (b == 0) { air++; loadedAbove = true; continue; }
            if (!loadedAbove || air < 1) return Ground.Unknown;
            if (_terrain.IsFluid(b) || !_terrain.IsSoil(b) || air < 3) return Ground.None;
            // Unloaded terrain above could be an overhang or a cave ceiling: only a long open stretch counts as sky.
            if (gapAbove && air < MinOpenAir) return Ground.Unknown;
            groundY = y;
            return Ground.Found;
        }
        return Ground.Unknown;
    }

    /// <summary>Air a soil block needs above it, below unloaded terrain, before it counts as open ground and not a cave floor.</summary>
    public const int MinOpenAir = 20;

    private void AddTree(Region region, Tree tree)
    {
        if (_pendingCuts.Remove((tree.X, tree.Z), out var cuts))
        {
            if (cuts.Contains(0)) return; // Felled elsewhere before this world placed it.
            foreach (uint key in cuts) tree.Removed.Add(key);
        }
        region.Trees.Add(tree);
        Changed(region);
    }

    // Cuts made by other players on trees this forest has not placed yet, by base column.
    private readonly Dictionary<(int X, int Z), HashSet<uint>> _pendingCuts = new();
    // Saplings other players planted where the terrain was not loaded yet.
    private readonly List<(int X, int Y, int Z, uint Roll)> _pendingPlants = new();
    private float _sincePlantRetry;

    /// <summary>
    /// Applies a cut another player made (multiplayer): the branch with <paramref name="branchKey"/> of the tree
    /// standing on column (x, z), or the whole tree for key 0. Returns the felled tree (for its falling animation) or
    /// null. A tree this world has not placed yet gets the cut when it is placed. Cutting twice changes nothing.
    /// </summary>
    public Tree? ApplyCut(int x, int z, uint branchKey)
    {
        x = WorldWrap.Block(x); z = WorldWrap.Block(z);
        var tree = Nearby(x, z, 0).FirstOrDefault(t => t.X == x && t.Z == z);
        if (tree == null)
        {
            if (!_pendingCuts.TryGetValue((x, z), out var set)) _pendingCuts[(x, z)] = set = new();
            set.Add(branchKey);
            return null;
        }
        var region = RegionOfTree(tree);
        if (branchKey == 0)
        {
            region?.Trees.Remove(tree);
            if (region != null) Changed(region);
            return tree;
        }
        if (!tree.Removed.Add(branchKey)) return null;
        tree.Invalidate();
        if (region != null) Changed(region);
        return null;
    }

    /// <summary>
    /// Applies a sapling another player planted (multiplayer). Nothing happens when a tree already stands there (the
    /// planter's own echo); where the ground is not loaded yet it is tried again later.
    /// </summary>
    public void ApplyPlant(int x, int y, int z, uint roll)
    {
        x = WorldWrap.Block(x); z = WorldWrap.Block(z);
        if (Nearby(x, z, 0).Any(t => t.X == x && t.Z == z)) return;
        if (_terrain.BlockIfLoaded(x, y - 1, z) == null) { _pendingPlants.Add((x, y, z, roll)); return; }
        Plant(x, y, z, roll);
    }

    private void RetryPlants(float seconds)
    {
        if (_pendingPlants.Count == 0 || (_sincePlantRetry += seconds) < 1) return;
        _sincePlantRetry = 0;
        for (int i = _pendingPlants.Count - 1; i >= 0; i--)
        {
            var (x, y, z, roll) = _pendingPlants[i];
            if (_terrain.BlockIfLoaded(x, y - 1, z) == null) continue;
            _pendingPlants.RemoveAt(i);
            if (!Nearby(x, z, 0).Any(t => t.X == x && t.Z == z)) Plant(x, y, z, roll);
        }
    }

    private void Changed(Region region, bool growthOnly = false)
    {
        region.Version++;
        if (!growthOnly) region.Shape++;
        region.CellsStale = true;
        RegionChanged?.Invoke((region.X, region.Z));
    }

    private void Grow(Region region, float seconds)
    {
        if (seconds <= 0 || region.Trees.Count == 0) return;
        bool changed = false;
        foreach (var tree in region.Trees)
        {
            if (tree.Maturity >= TreeGrowth.MaxMaturity || tree.Stunted) continue;
            float rate = seconds * GrowthRate / (tree.Species.GrowMinutes * 60);
            // Old trees still thicken, but slowly.
            if (tree.Maturity >= 1) rate *= 0.25f;
            int before = Tree.Step(tree.Maturity);
            tree.Maturity = Math.Min(TreeGrowth.MaxMaturity, tree.Maturity + rate);
            if (Tree.Step(tree.Maturity) != before) changed = true;
        }
        if (changed) Changed(region, growthOnly: true);
    }

    private void CheckGround(Region region)
    {
        for (int i = region.Trees.Count - 1; i >= 0; i--)
        {
            var tree = region.Trees[i];
            if (_terrain.BlockIfLoaded(tree.X, tree.Y - 1, tree.Z) is { } below && !_terrain.IsSolid(below))
            {
                region.Trees.RemoveAt(i);
                Changed(region);
                TreeToppled?.Invoke(tree);
                continue;
            }
            // A tree whose tip reaches a solid block (a roof, an overhang) stops growing until it is cleared.
            if (tree.Maturity < TreeGrowth.MaxMaturity)
            {
                var tip = tree.Base + tree.Trunk.Points[^1];
                int tipY = (int)MathF.Floor(tip.Y);
                bool blocked = false;
                for (int y = tree.Y + 1; y <= tipY + 1 && !blocked; y++)
                    blocked = _terrain.BlockIfLoaded(tree.X, y, tree.Z) is { } b && _terrain.IsSolid(b);
                tree.Stunted = blocked;
            }
        }
    }

    private void RefreshTrunkCells(Region region)
    {
        foreach (var cell in region.TrunkCells)
            if (_trunkCells.TryGetValue(cell, out int count)) { if (count <= 1) _trunkCells.Remove(cell); else _trunkCells[cell] = count - 1; }
        region.TrunkCells.Clear();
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
        var seen = new HashSet<(int, int)>();
        for (int x = minX; x <= maxX + RegionSize; x += RegionSize)
        for (int z = minZ; z <= maxZ + RegionSize; z += RegionSize)
        {
            var key = RegionOf(Math.Min(x, maxX), Math.Min(z, maxZ));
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
        var (volume, leaves) = skeleton.Subtree(hit.Branch);
        var region = RegionOfTree(tree);
        if (hit.Branch == 0)
        {
            region?.Trees.Remove(tree);
            if (region != null) Changed(region);
            return new TreeCut(volume, leaves, true, tree.Maturity);
        }
        tree.Removed.Add(skeleton.Branches[hit.Branch].Key);
        tree.Invalidate();
        if (region != null) Changed(region);
        return new TreeCut(volume, leaves, false, tree.Maturity);
    }

    private Region? RegionOfTree(Tree tree) => _regions.GetValueOrDefault(RegionOf(tree.X, tree.Z));

    /// <summary>
    /// Plants a sapling standing in cell (x, y, z) on the block below; the species follows the biome. False when the
    /// block below is no soil or a tree already stands within a block and a half.
    /// </summary>
    public bool Plant(int x, int y, int z, uint roll, float maturity = 0)
    {
        if (_terrain.BlockIfLoaded(x, y - 1, z) is not { } below || !_terrain.IsSoil(below)) return false;
        if (TreePlacement.ForPlanting(_biomeAt(x, z), _trees.Length > 0 ? _trees : Species, roll) is not { } species) return false;
        var key = RegionOf(x, z);
        if (!_regions.TryGetValue(key, out var region)) _regions[key] = region = new Region(key.X, key.Z);
        foreach (var nearby in Nearby(x, z, 2))
            if (Math.Abs(nearby.X - x) <= 1 && Math.Abs(nearby.Z - z) <= 1) return false;
        _pendingCuts.Remove((WorldWrap.Block(x), WorldWrap.Block(z))); // A new tree, not the one cut there before.
        AddTree(region, new Tree(_nextId++, WorldWrap.Block(x), y, WorldWrap.Block(z), species, roll * 2654435761u ^ 0x9E37u, maturity));
        return true;
    }

    /// <summary>Trees whose base is within <paramref name="blocks"/> columns of (x, z).</summary>
    public IEnumerable<Tree> Nearby(int x, int z, int blocks)
    {
        var seen = new HashSet<(int, int)>();
        for (int dx = -blocks; dx <= blocks + RegionSize; dx += RegionSize)
        for (int dz = -blocks; dz <= blocks + RegionSize; dz += RegionSize)
        {
            var key = RegionOf(x + Math.Min(dx, blocks), z + Math.Min(dz, blocks));
            if (!seen.Add(key) || !_regions.TryGetValue(key, out var region)) continue;
            foreach (var tree in region.Trees)
                if (Math.Abs(tree.X - x) <= blocks && Math.Abs(tree.Z - z) <= blocks) yield return tree;
        }
    }

    // ---- saving ----

    /// <summary>Every region with something decided: its key, decided cells and trees (for <see cref="ForestStore"/>).</summary>
    internal IEnumerable<Region> RegionsToSave => _regions.Values.Where(r => r.Decided != 0 || r.Trees.Count > 0);

    internal void Restore(int rx, int rz, int decided, IEnumerable<(int X, int Y, int Z, string Species, uint Seed, float Maturity, uint[] Removed)> trees)
    {
        var region = new Region(rx, rz) { Decided = decided };
        foreach (var t in trees)
        {
            var species = Species.FirstOrDefault(s => s.Name == t.Species);
            if (species == null) continue;
            var tree = new Tree(_nextId++, t.X, t.Y, t.Z, species, t.Seed, t.Maturity);
            foreach (uint key in t.Removed) tree.Removed.Add(key);
            region.Trees.Add(tree);
        }
        _regions[(rx, rz)] = region;
        Changed(region);
    }

    internal Region? RegionAt((int X, int Z) key) => _regions.GetValueOrDefault(key);
}
