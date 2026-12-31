using System.Collections.Concurrent;
using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Networking;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Natural trees in a running world. The <see cref="Forest"/> (Core) places, grows and cuts them on the tick; this system
/// meshes each <see cref="ForestRegion"/> on worker threads at a detail level chosen by distance, uploads the batches on
/// the main thread, draws them in a render pass, lets the player cut branches, pick fruit and fell trees (an
/// <see cref="IAimTarget"/>), hands over to <see cref="FarVegetation"/> where the meshes end, turns placed saplings into young trees, lets felled trees tip over, and saves the forest.
/// </summary>
public sealed class Trees : IGameFeature, IAimTarget
{
    public static int Order => 50;

    public static IGameSystem? Create(GameWorld game)
    {
        if (!game.Settings.Trees || !game.Settings.NaturalTrees) return null;
        var trees = new Trees(game.Gpu, game.Engine, game.Player, game.Renderer, game.Particles, game.Multiplayer != null)
        {
            RainIntensity = () => game.Weather.RainAt(game.ViewPosition),
            PlaySound = game.PlaySound
        };
        if (game.Multiplayer is { } server) trees.Connect(server);
        return trees;
    }

    /// <summary>Region distance (blocks, centre to camera) up to which each detail level is used; beyond the last, 3.</summary>
    public static readonly float[] DetailDistances = [40, 96, 180];
    /// <summary>Per detail level: seconds a batch may lag behind trees that only grew (cuts and new trees rebuild at once).</summary>
    public static readonly float[] GrowthRebuildSeconds = [0, 4, 15, 45];
    /// <summary>Batches built per frame at most, and finished batches uploaded per frame at most.</summary>
    public const int MaxBuildsInFlight = 4, MaxUploadsPerFrame = 6;
    /// <summary>Seconds a felled tree takes to fall, and how long it lies before it is gone.</summary>
    public const float FallSeconds = 1.7f, LieSeconds = 0.5f;

    private sealed class Batch
    {
        public TreeBatchMesh? Mesh;
        public int Version = -1, Detail = -1, Shape = -1;
        public float BuiltAt;
        public bool Building;
        public List<int> TreeIds = [];
    }

    private sealed record Built(ForestRegion Region, int Version, int Shape, int Detail, Vector3 Origin, List<TreeVertex> Vertices, List<uint> Indices, List<int> TreeIds);

    private sealed class Falling
    {
        public required TreeBatchMesh Mesh;
        public Vector3 Axis;
        public float Time;
        public Vector3 Base;
        public float Height;
        public ushort Leaves, Log;
    }

    private readonly Gpu _gpu;
    private readonly EngineContext _context;
    private readonly PlayerCharacter _player;
    private readonly BlockParticles? _particles;
    private readonly TreeRenderer _renderer;
    private readonly TreePass _pass;
    private readonly Dictionary<ForestRegion, Batch> _batches = new();
    private readonly ConcurrentQueue<Built> _built = new();
    private readonly List<Falling> _falling = [];
    private readonly List<(TreeBatchMesh, Matrix4x4)> _draws = [];
    private readonly ushort _log, _leaves, _sapling;
    private readonly BlockRegistry _registry;
    private readonly float _logHardness;
    private float _time;
    private int _inFlight;
    // The player's eyes: what is near is chosen from there, also while another camera shows the world.
    private Vector3 _eye;
    private readonly VegetationLoader<List<GeneratedPlant>> _loader;
    private readonly FarVegetation _far;
    private string _terrain;

    public Forest Forest { get; }

    public Trees(Gpu gpu, EngineContext context, PlayerCharacter player, Renderer renderer, BlockParticles? particles, bool multiplayer)
    {
        _gpu = gpu;
        _context = context;
        _player = player;
        _particles = particles;
        var settings = context.Settings;
        var registry = context.BlockRegistry;
        _log = registry.GetRoleBlock(BlockRoles.Log);
        _leaves = registry.GetRoleBlock(BlockRoles.Leaves);
        _registry = registry;
        _sapling = registry.GetRoleBlock(BlockRoles.Sapling);
        _logHardness = _log != 0 ? registry.GetHardness(_log) : 2;
        Func<int, int, Biome> biomeAt = (x, z) => context.TerrainGenerator.Biomes.At(x, z);
        var species = TreeSpecies.LoadAll();
        var generator = new VegetationGenerator(context.TerrainGenerator, species);
        _terrain = context.NoiseCalculator.CurrentNodeTree;
        _loader = new(context.JobScheduler, JobPriority.Streaming, generator.Generate);
        var ground = new ChunkForestTerrain(context.ChunkProvider, registry);
        Forest = new Forest(species, biomeAt, ground, _loader.Take)
        {
            Collision = !multiplayer,
            Shared = multiplayer
        };
        if (EnvironmentGrowth() is { } rate) Forest.GrowthRate = rate;
        // A server tells what happened to its trees, from the start: on top of an old state here it would happen twice.
        if (!multiplayer && context.ChunkStore is { } store && ForestStore.TryLoad(Forest, store.Directory))
            Console.WriteLine($"[Trees] Loaded {Forest.TreeCount} trees");
        // On a server the predicted movement has to stop at the same trunks as the server's, however far the trees have grown here.
        if (multiplayer)
            _sharedTrunks = new SharedTrunks(context.JobScheduler, generator, species, biomeAt,
                (x, y, z) => ground.BlockIfLoaded(x, y, z) is not { } block || ground.IsSolid(block));
        context.World.ExtraSolid = _sharedTrunks != null ? _sharedTrunks.IsTrunkCell : Forest.IsTrunkCell;
        _renderer = new TreeRenderer(gpu, registry);
        _far = new FarVegetation(gpu, context, Forest, _renderer, generator);
        _pass = new TreePass(this);
        renderer.AddPass(_pass);
        player.AimTargets.Add(this);
        player.BlockPlaced += OnBlockPlaced;
        Forest.TreeToppled += tree =>
        {
            // The server does not look after the ground of trees; whoever stands near tells it.
            Send(new TreeEvent(TreeEventKind.Cut, tree.X, tree.Y, tree.Z, 0));
            var eye = _player.Camera.Position;
            var basePos = WorldWrap.NearestImage(tree.Base, eye);
            if (Vector3.Distance(basePos, eye) < Radius) StartFall(tree, tree.Skeleton, basePos, eye);
        };
        Console.WriteLine($"[Trees] {Forest.Species.Count} species: {string.Join(", ", Forest.Species.Select(s => s.Name))}");
    }

    // EDWINCRAFT_TREE_GROWTH=60 makes trees grow 60 times faster, to watch a sapling grow up.
    private static float? EnvironmentGrowth() =>
        float.TryParse(Environment.GetEnvironmentVariable("EDWINCRAFT_TREE_GROWTH"), System.Globalization.CultureInfo.InvariantCulture, out float r) && r > 0 ? r : null;

    private Multiplayer? _network;
    private readonly SharedTrunks? _sharedTrunks;
    private readonly HashSet<TreeEvent> _sent = new();

    /// <summary>Shares cuts and planted saplings with the other players on the server, and applies theirs.</summary>
    public void Connect(Multiplayer network)
    {
        _network = network;
        network.TreeChanged += OnRemoteChange;
    }

    private void Send(TreeEvent change)
    {
        if (_network == null) return;
        _sharedTrunks?.Apply(change);
        _sent.Add(change);
        _network.SendTree(change);
    }

    private void OnRemoteChange(TreeEvent change)
    {
        // Not asked for in _sent: the same fruit is picked again and again, and picking it twice changes nothing.
        if (change.Kind is TreeEventKind.Pick or TreeEventKind.Regrow)
        {
            Forest.ApplyPick(change.X, change.Y, change.Z, change.Value, back: change.Kind == TreeEventKind.Regrow);
            return;
        }
        _sharedTrunks?.Apply(change);
        if (change.Kind == TreeEventKind.Age)
        {
            Forest.ApplyAge(change.X, change.Y, change.Z, change.Value);
            return;
        }
        if (_sent.Remove(change)) return; // Our own change coming back.
        if (change.Kind == TreeEventKind.Plant)
        {
            Forest.ApplyPlant(change.X, change.Y, change.Z, change.Value);
            return;
        }
        if (Forest.ApplyCut(change.X, change.Y, change.Z, change.Value) is { } felled)
        {
            var eye = _player.Camera.Position;
            var basePos = WorldWrap.NearestImage(felled.Base, eye);
            // Falls away from where the other player most likely stood: unknown here, so away from this player.
            StartFall(felled, felled.Skeleton, basePos, eye);
        }
    }

    /// <summary>Rain strength (0..1); trees sway harder in the rain.</summary>
    public Func<float>? RainIntensity { get; set; }

    // The meshes reach as far as the loaded LOD0 chunks, horizontally and vertically.
    private float Radius => _context.Settings.RenderDistance * 16f;
    private float VerticalRadius => _context.Settings.VerticalRenderDistance * 16f;
    /// <summary>How many blocks of distance a block of height difference counts as, so both ends fall together.</summary>
    private float VerticalScale => Radius / VerticalRadius;

    public void Tick(double seconds)
    {
        // The Node Editor replaced the terrain: other ground, other trees.
        if (_context.NoiseCalculator.CurrentNodeTree is var terrain && terrain != _terrain)
        {
            _terrain = terrain;
            _loader.Clear();
            Forest.Clear();
            _far.Clear();
        }
        _sharedTrunks?.Prepare(_player.Camera.Position);
        Forest.Update(_player.Camera.Position, Radius, VerticalRadius, (float)seconds);
    }

    public void Update(float seconds)
    {
        _time += seconds;
        _sharedTrunks?.Advance(seconds);
        for (int i = _falling.Count - 1; i >= 0; i--)
        {
            var f = _falling[i];
            f.Time += seconds;
            if (f.Time < FallSeconds + LieSeconds) continue;
            Land(f);
            _renderer.Delete(f.Mesh);
            _falling.RemoveAt(i);
        }
    }

    /// <summary>Takes the trees off a building's ground, near and far.</summary>
    public void Clear(StructureSite site)
    {
        // As far as the generator keeps new trees away.
        const int around = VegetationGenerator.TreeDistance;
        int minX = site.X - around, minZ = site.Z - around, maxX = site.X + site.SizeX - 1 + around, maxZ = site.Z + site.SizeZ - 1 + around;
        Forest.RemoveIn(minX, site.MinY - 4, minZ, maxX, site.MaxY + 4, maxZ);
        var tiles = new HashSet<VegetationTile>();
        foreach (int x in new[] { minX, maxX })
        foreach (int z in new[] { minZ, maxZ })
        foreach (int y in new[] { site.MinY - 4, site.MaxY + 4 }) tiles.Add(VegetationTile.Of(x, y, z));
        foreach (var tile in tiles) _far.Renew(tile);
    }

    // Debris where the fallen crown hits the ground.
    private void Land(Falling f)
    {
        if (_particles == null) return;
        var down = Vector3.Normalize(Vector3.Cross(f.Axis, Vector3.UnitY));
        for (float d = 1; d < f.Height; d += 1.5f)
        {
            var point = f.Base + down * d;
            ushort block = d > f.Height * 0.45f && f.Leaves != 0 ? f.Leaves : f.Log;
            if (block != 0) _particles.Spawn(point - new Vector3(0.5f), _context.BlockRegistry.Get(block, BlockDefinitionLoader.Top));
        }
    }

    public void BeforeRender(Camera viewer, bool paused)
    {
        _eye = _player.Camera.Position;
        _far.Update(_eye, _time - _lastFarUpdate);
        _lastFarUpdate = _time;
        UploadFinished();
        ScheduleBuilds();
    }

    private float _lastFarUpdate;

    private void ScheduleBuilds()
    {
        float radius = Radius + 16;
        // Drop batches of regions that left the view distance.
        List<ForestRegion>? gone = null;
        foreach (var (key, batch) in _batches)
        {
            if (Distance(key) <= radius + 32 && (batch.Mesh == null || Forest.RegionTrees(key).Trees.Count > 0)) continue;
            if (batch.Building) continue;
            if (batch.Mesh != null) _renderer.Delete(batch.Mesh);
            (gone ??= []).Add(key);
        }
        if (gone != null) foreach (var key in gone) _batches.Remove(key);

        // Nearest first: what changed or needs another detail level.
        var wanted = new List<(ForestRegion Key, float Distance)>();
        foreach (var key in Forest.ActiveRegions)
        {
            float distance = Distance(key);
            if (distance > radius) continue;
            var (trees, version) = Forest.RegionTrees(key);
            _batches.TryGetValue(key, out var batch);
            int detail = DetailFor(distance);
            if (batch is { Building: true }) continue;
            if (trees.Count == 0 && batch?.Mesh == null) continue;
            if (batch != null && batch.Version == version && batch.Detail == detail) continue;
            // Far regions show growth steps late: a step is barely visible there and rebuilding costs worker time.
            if (batch != null && batch.Detail == detail && batch.Shape == Forest.RegionShape(key) && _time - batch.BuiltAt < GrowthRebuildSeconds[detail]) continue;
            wanted.Add((key, distance));
        }
        foreach (var (key, distance) in wanted.OrderBy(w => w.Distance))
        {
            if (_inFlight >= MaxBuildsInFlight) break;
            StartBuild(key, DetailFor(distance));
        }
    }

    // Blocks from the player to the region's centre line, height differences scaled like the end of the meshes.
    private float Distance(ForestRegion key)
    {
        var center = new Vector3((key.X + 0.5f) * Forest.RegionSize, 0, (key.Z + 0.5f) * Forest.RegionSize);
        center = WorldWrap.NearestImage(center, _eye);
        float flat = new Vector2(center.X - _eye.X, center.Z - _eye.Z).Length();
        float bottom = key.Layer * Forest.LayerHeight, top = bottom + Forest.LayerHeight;
        float vertical = MathF.Max(0, MathF.Max(bottom - _eye.Y, _eye.Y - top));
        return MathF.Max(flat, vertical * VerticalScale);
    }

    private static int DetailFor(float distance)
    {
        for (int i = 0; i < DetailDistances.Length; i++)
            if (distance <= DetailDistances[i]) return i;
        return DetailDistances.Length;
    }

    // Meshes take megabytes for the moment between building and uploading them.
    private readonly ConcurrentBag<(List<TreeVertex> Vertices, List<uint> Indices)> _spareLists = [];

    private void StartBuild(ForestRegion key, int detail)
    {
        var (trees, version) = Forest.RegionTrees(key);
        int shape = Forest.RegionShape(key);
        if (!_batches.TryGetValue(key, out var batch)) _batches[key] = batch = new Batch();
        batch.Building = true;
        _inFlight++;
        var origin = new Vector3(key.X * Forest.RegionSize, key.Layer * Forest.LayerHeight, key.Z * Forest.RegionSize);
        // Snapshot what the worker needs; skeletons are grown there, so the main thread never waits on them.
        var jobs = trees.Select(t => (t.Id, t.Species, t.Seed, Step: Tree.Step(t.Maturity), Removed: t.Removed.Count == 0 ? null : t.Removed.ToHashSet(), Picked: t.PickedFruits(), Offset: t.Base - origin)).ToList();
        Task.Run(() =>
        {
            var (vertices, indices) = _spareLists.TryTake(out var spare) ? spare : ([], []);
            var ids = new List<int>();
            try
            {
                var inputs = new List<TreeMeshInput>();
                foreach (var job in jobs)
                {
                    var skeleton = TreeSkeleton.Grow(job.Species, job.Seed, Tree.StepMaturity(job.Step), job.Removed, job.Picked);
                    inputs.Add(new TreeMeshInput(skeleton, job.Offset, (ushort)ids.Count));
                    ids.Add(job.Id);
                }
                TreeMesher.Build(inputs, detail, vertices, indices);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"[Trees] Meshing region {key} failed: {e.Message}");
            }
            _built.Enqueue(new Built(key, version, shape, detail, origin, vertices, indices, ids));
        });
    }

    private void UploadFinished()
    {
        for (int n = 0; n < MaxUploadsPerFrame && _built.TryDequeue(out var built); n++)
        {
            _inFlight--;
            if (_batches.TryGetValue(built.Region, out var batch)) Upload(batch, built);
            built.Vertices.Clear();
            built.Indices.Clear();
            _spareLists.Add((built.Vertices, built.Indices));
        }
    }

    private void Upload(Batch batch, Built built)
    {
        batch.Building = false;
        if (batch.Mesh != null) _renderer.Delete(batch.Mesh);
        batch.Mesh = _renderer.Upload(built.Origin, built.Vertices, built.Indices);
        batch.Version = built.Version;
        batch.Shape = built.Shape;
        batch.BuiltAt = _time;
        batch.Detail = built.Detail;
        batch.TreeIds = built.TreeIds;
    }

    // ---- aiming and cutting ----

    private TreeHit? _aimed;

    public AimHit? Aim(Vector3 eye, Vector3 direction, float maxDistance)
    {
        _aimed = Forest.Raycast(eye, direction, maxDistance);
        if (_aimed is not { } hit) return null;
        var branch = hit.Tree.Skeleton.Branches[hit.Branch];
        var pickable = FruitAt(hit, eye, direction, maxDistance);
        // Thick wood takes longer: a full-grown trunk several seconds, a twig with leaves a moment.
        float diameter = branch.Radii[0] * 2;
        var tool = Core.Player.Toolbox.For(_log, _player.Inventory, _context.BlockRegistry);
        float seconds = Core.Player.BlockMining.BreakSeconds(_logHardness, tool?.Speed ?? 1) * Math.Clamp(diameter / 0.3f, 0.2f, MaxThickness);
        return new AimHit(hit.Distance, KeyOf(hit), seconds, walking => Cut(hit, walking, eye), Label: Describe(hit) + (pickable != null ? ", fruit to pick" : ""),
            Strike: () => Strike(hit, eye + direction * hit.Distance, direction),
            Use: pickable is { } fruit ? walking => Pick(hit.Tree, fruit, walking, eye) : null,
            Tool: tool);
    }

    /// <summary>How far behind the first leaf or twig a fruit may hang and still be picked.</summary>
    public const float FruitDepth = 1.2f;

    private static TreeFruit? FruitAt(TreeHit hit, Vector3 eye, Vector3 direction, float maxDistance) =>
        hit.Tree.Skeleton.FruitAlong(eye - WorldWrap.NearestImage(hit.Tree.Base, eye), direction, MathF.Min(maxDistance, hit.Distance + FruitDepth), out _);

    private void Pick(Tree tree, TreeFruit fruit, bool walking, Vector3 eye)
    {
        if (!Forest.Pick(tree, fruit.Hash)) return;
        _network?.SendTree(new TreeEvent(TreeEventKind.Pick, tree.X, tree.Y, tree.Z, fruit.Hash));
        // Leaves rustle and a few come off.
        _player.RaiseBlockBroken(WorldWrap.NearestImage(tree.Base, eye) + fruit.Center - new Vector3(0.5f), _leaves);
        if (walking && _context.BlockRegistry.TryGetBlockId(tree.Species.Fruit, out ushort block)) _player.Inventory.Add(block);
    }

    /// <summary>Thickest wood counts as this many times a 0.3 block branch for mining time (a full-grown trunk ~3.75 s).</summary>
    public const float MaxThickness = 2.5f;

    /// <summary>Plays a sound effect at a position (Content/*/Sounds, name or name_0, name_1 ...).</summary>
    public Action<Vector3, string>? PlaySound { get; set; }

    public const string ChopSound = "tree_chop", FallSound = "tree_fall", SnapSound = "branch_snap";

    // One swing while mining: a chop and wood chips on a branch or the trunk; leafy twigs only shed a few leaves.
    private void Strike(TreeHit hit, Vector3 point, Vector3 direction)
    {
        var branch = hit.Tree.Skeleton.Branches[Math.Clamp(hit.Branch, 0, hit.Tree.Skeleton.Branches.Count - 1)];
        bool wood = hit.IsTrunk || branch.Radii[0] >= 0.05f;
        if (wood) PlaySound?.Invoke(point, ChopSound);
        ushort block = wood ? _log : _leaves;
        if (block != 0) _particles?.Spawn(point - direction * 0.2f - new Vector3(0.5f), _context.BlockRegistry.Get(block, BlockDefinitionLoader.Top));
    }

    private static string Describe(TreeHit hit)
    {
        var tree = hit.Tree;
        string part = hit.IsTrunk ? "trunk" : hit.Tree.Skeleton.Branches[hit.Branch].Level == 1 ? "branch" : "twig";
        string age = tree.Maturity < 1 ? $"{tree.Maturity * 100:0} % grown" : "full-grown";
        return $"{tree.Species.Name} tree ({part}), {tree.Skeleton.Height:0.0} m, {age}";
    }

    private static long KeyOf(TreeHit hit) => (long)hit.Tree.Id << 20 | (uint)hit.Branch;

    private void Cut(TreeHit hit, bool walking, Vector3 eye)
    {
        var tree = hit.Tree;
        var skeleton = tree.Skeleton;
        var basePos = WorldWrap.NearestImage(tree.Base, eye);
        var branch = skeleton.Branches[Math.Clamp(hit.Branch, 0, skeleton.Branches.Count - 1)];
        var point = basePos + branch.At(0.15f).Point;
        if (hit.IsTrunk) StartFall(tree, skeleton, basePos, eye);
        uint key = skeleton.Branches[Math.Clamp(hit.Branch, 0, skeleton.Branches.Count - 1)].Key;
        var cut = Forest.Cut(hit);
        Send(new TreeEvent(TreeEventKind.Cut, tree.X, tree.Y, tree.Z, hit.Branch == 0 ? 0 : key));
        _player.RaiseBlockBroken(point - new Vector3(0.5f), hit.IsTrunk || cut.Leaves == 0 ? _log : _leaves);
        if (!hit.IsTrunk) PlaySound?.Invoke(point, SnapSound);
        if (!walking) return;
        var (logs, leaves, saplings) = Yield(cut, tree.Seed);
        if (_log != 0 && logs > 0) _player.Inventory.Add(_log, logs);
        if (_leaves != 0 && leaves > 0) _player.Inventory.Add(_leaves, leaves);
        if (_sapling != 0 && saplings > 0) _player.Inventory.Add(_sapling, saplings);
        if (_context.BlockRegistry.TryGetBlockId(tree.Species.Fruit, out ushort fruit)) _player.Inventory.Add(fruit, cut.Fruits);
    }

    /// <summary>Fells a tree with force: it tips away from <paramref name="from"/> and nobody gets the wood.</summary>
    public void Topple(Tree tree, Vector3 from)
    {
        StartFall(tree, tree.Skeleton, WorldWrap.NearestImage(tree.Base, _player.Camera.Position), WorldWrap.NearestImage(from, _player.Camera.Position));
        Forest.Cut(new TreeHit(tree, 0, 0));
        Send(new TreeEvent(TreeEventKind.Cut, tree.X, tree.Y, tree.Z, 0));
    }

    /// <summary>
    /// What a cut gives a walking player: a log per half cubic block of wood, a leaves block per ten leaf clusters, and
    /// saplings from felled trees (one or two from grown trees; a felled sapling gives itself back).
    /// </summary>
    public static (int Logs, int Leaves, int Saplings) Yield(TreeCut cut, uint seed)
    {
        int logs = Math.Min(64, (int)MathF.Round(cut.Volume * 2));
        // Even a small leafy twig gives a leaves block, so trimming a tree is worth the time it takes.
        int leaves = cut.Leaves > 0 ? Math.Clamp((int)MathF.Round(cut.Leaves / 10f), 1, 32) : 0;
        int saplings = !cut.Felled ? 0 : cut.Maturity < 0.25f ? 1 : cut.Maturity >= 0.6f ? 1 + (int)(seed & 1) : 0;
        if ((cut.Felled && cut.Maturity >= 0.25f) || cut.Volume >= 0.1f) logs = Math.Max(1, logs);
        return (logs, leaves, saplings);
    }

    private void StartFall(Tree tree, TreeSkeleton skeleton, Vector3 basePos, Vector3 eye)
    {
        if (tree.Maturity < 0.2f) return;
        // Creaks while it tips over; the take's crash lands with the crown (FallSeconds).
        PlaySound?.Invoke(basePos + new Vector3(0, MathF.Min(4, skeleton.Height * 0.3f), 0), FallSound);
        var vertices = new List<TreeVertex>();
        var indices = new List<uint>();
        TreeMesher.Build([new TreeMeshInput(skeleton, Vector3.Zero, 0)], 1, vertices, indices);
        if (_renderer.Upload(basePos, vertices, indices) is not { } mesh) return;
        // Away from the player, towards the side the crown leans to.
        var away = new Vector3(basePos.X - eye.X, 0, basePos.Z - eye.Z);
        var lean = new Vector3(skeleton.BoundsCenter.X, 0, skeleton.BoundsCenter.Z);
        var direction = away.LengthSquared() > 1e-4f ? Vector3.Normalize(away) : Vector3.UnitX;
        if (lean.LengthSquared() > 0.25f) direction = Vector3.Normalize(direction + Vector3.Normalize(lean) * 0.5f);
        _falling.Add(new Falling
        {
            Mesh = mesh, Axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, direction)) * -1, Base = basePos,
            Height = skeleton.Height, Leaves = _leaves, Log = _log
        });
    }

    /// <summary>Rotation of a falling tree: slow at first, faster as it goes, a small bounce when it lands.</summary>
    public static float FallAngle(float time)
    {
        if (time >= FallSeconds) return MathF.PI / 2 * 0.97f;
        float t = time / FallSeconds;
        return MathF.PI / 2 * 0.97f * t * t * t;
    }

    // A placed sapling becomes a young tree at once, or goes back into the inventory when nothing can grow there.
    private void OnBlockPlaced(Vector3 position, ushort block)
    {
        string? fruit = _registry.FruitOfSapling(block);
        if (fruit == null && (_sapling == 0 || block != _sapling)) return;
        int x = (int)position.X, y = (int)position.Y, z = (int)position.Z;
        _context.World.SetBlock(x, y, z, 0);
        uint? rolled = fruit == null ? (uint)Random.Shared.Next() : Forest.RollFor(fruit, x, z, Random.Shared);
        if (rolled is { } roll && Forest.Plant(x, y, z, roll)) Send(new TreeEvent(TreeEventKind.Plant, x, y, z, roll));
        else if (_player.IsWalking) _player.Inventory.Add(block);
    }

    // ---- drawing ----

    /// <summary>What the aimed branch range is (and its batch), lit up brighter, pulsing darker while it is mined.</summary>
    private TreeHighlight? Highlight()
    {
        if (_player.AimedTarget() is not { } aimed || _aimed is not { } hit || aimed.Key != KeyOf(hit)) return null;
        if (!_batches.TryGetValue(Forest.RegionOf(hit.Tree.X, hit.Tree.Y, hit.Tree.Z), out var batch) || batch.Mesh == null) return null;
        int index = batch.TreeIds.IndexOf(hit.Tree.Id);
        if (index < 0) return null;
        var skeleton = hit.Tree.Skeleton;
        int last = skeleton.Branches[hit.Branch].LastDescendant;
        float progress = _player.TargetProgress;
        return new TreeHighlight(batch.Mesh, index, hit.Branch, last, 0.35f - progress * 0.6f);
    }

    private static Matrix4x4 Turned(Falling f) => Matrix4x4.CreateFromAxisAngle(f.Axis, FallAngle(f.Time));

    private void Draw(in FrameContext frame)
    {
        _draws.Clear();
        // Culled with the player's camera also while the debug camera looks on, like the terrain.
        foreach (var batch in _batches.Values)
            if (batch.Mesh is { } mesh && mesh.IsVisible(frame.CullingFrustum, frame.CullingPosition))
                _draws.Add((mesh, Matrix4x4.Identity));
        foreach (var f in _falling)
            if (f.Mesh.IsVisibleTurned(frame.CullingFrustum, frame.CullingPosition))
                _draws.Add((f.Mesh, Turned(f)));
        _renderer.FadeEnd = Radius;
        _renderer.FadeCenter = _eye;
        _renderer.FadeVertical = VerticalScale;
        float wind = 1 + 1.6f * Math.Clamp(RainIntensity?.Invoke() ?? 0, 0, 1);
        _renderer.Draw(_draws, frame.ViewerPosition, frame.View, frame.Projection, frame.Light, frame.FogColor, frame.FogStart, frame.FogEnd,
            (float)(_time % 3600), wind, Highlight(), frame.Occlusion);
        _far.Draw(frame, _eye, Radius, VerticalScale);
    }

    public void Save()
    {
        if (_network == null && _context.ChunkStore is { } store)
        {
            try { ForestStore.Save(Forest, store.Directory); }
            catch (IOException e) { Console.Error.WriteLine($"[Trees] Could not save: {e.Message}"); }
        }
    }

    public void Exit()
    {
        if (_network != null) _network.TreeChanged -= OnRemoteChange;
        _player.AimTargets.Remove(this);
        _player.BlockPlaced -= OnBlockPlaced;
        _context.World.ExtraSolid = null;
        foreach (var batch in _batches.Values) if (batch.Mesh != null) _renderer.Delete(batch.Mesh);
        _batches.Clear();
        foreach (var f in _falling) _renderer.Delete(f.Mesh);
        _falling.Clear();
    }

    /// <summary>Trees after the terrain and before the characters.</summary>
    private sealed class TreePass(Trees owner) : IRenderPass, IShadowCaster
    {
        public int Order => 350;
        public void Draw(in FrameContext frame) => owner.Draw(frame);
        public void CastShadows(SunShadows shadows)
        {
            foreach (var batch in owner._batches.Values)
                if (batch.Mesh is { } mesh) TreeRenderer.CastShadow(shadows, mesh, Matrix4x4.Identity);
            foreach (var f in owner._falling) TreeRenderer.CastShadow(shadows, f.Mesh, Turned(f));
            owner._far.CastShadows(shadows, owner._eye, owner.Radius, owner.VerticalScale);
        }
        public void Dispose()
        {
            owner._far.Dispose();
            owner._renderer.Dispose();
        }
    }
}
