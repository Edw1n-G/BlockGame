
using EdwinCraft.Core.Blocks.Models;
using EdwinCraft.Core.Content.Mods;

namespace EdwinCraft.Core.Blocks;

/// <summary>Loads block definitions and texture paths, assigning block IDs and per-face texture layers without GPU access.</summary>
public class BlockRegistry : IDisposable
{
    private sealed record BlockDefinition
    {
        public required string Name { get; init; }
        public required ushort[] Layers { get; init; }
        public required HashSet<string> Tags { get; init; }
        public float Hardness { get; init; }
        public byte LightEmission { get; init; }
        public string DisplayName { get; init; } = "";
        public bool IsSolid { get; init; } = true;
        public bool IsTransparent { get; init; }
        public bool SeeThrough { get; init; }
        public bool IsFluid { get; init; }
        public float ContactDamage { get; init; }
        public float Food { get; init; }
        public float Smoothness { get; init; }
        public float Metal { get; init; }
        public float Fuel { get; init; }
        public string? Hum { get; init; }
        public string? Gives { get; init; }
        public (string Fluid, string Empty)? Bucket { get; init; }
        public bool Falls { get; init; }
        public int FlowRange { get; init; }
        public float FlowSeconds { get; init; }
        public string? Sound { get; init; }
        public string? Tint { get; init; }
        public System.Numerics.Vector2 Blades { get; init; }
        public BladeStyle BladeStyle { get; init; } = BladeStyle.Plain;
        public System.Numerics.Vector2 Scroll { get; init; }
        public float Wobble { get; init; }
        public OreVein? Ore { get; init; }
        public string? Door { get; init; }
        public BlockShape Shape { get; init; }
        public Slab? Slab { get; init; }
        public Stairs? Stairs { get; init; }
        public Mount? Mount { get; set; }
        /// <summary>Layers of the model's textures that shine.</summary>
        public ushort[] Shines { get; init; } = [];
        public Tool? Tool { get; init; }
        public ItemShape Item { get; init; } = new(1, 1, ItemShape.DefaultStack);
        public bool CarriedOnly { get; init; }
        public bool Layered { get; init; }
        public float Pace { get; init; } = 1;
        public float Pollinates { get; init; } = 1;
        public string? Sows { get; init; }
        public string? Bears { get; init; }
        // Set once all blocks have their IDs.
        public SlowChange? Becomes { get; set; }
        public BlockGift? Gift { get; set; }
        public IReadOnlyList<BlockDrop>? Drops { get; set; }
        public ushort Plant { get; set; }
        public ushort Seed { get; set; }
        public (ushort Dry, ushort Wet)? Moisture { get; set; }
    }

    private readonly Dictionary<string, ushort> _blockIdByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<ushort>> _blockIdsByTag = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ushort> _textureLayersByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ushort> _roles = new(StringComparer.OrdinalIgnoreCase);
    private List<BlockDefinition> _definitions = new();

    /// <summary>The 3D models of blocks that are no cubes.</summary>
    public BlockModels Models { get; private set; } = new();

    internal IReadOnlyList<string> TexturePaths { get; private set; } = [];
    /// <summary>The material maps of each texture, in the order of <see cref="TexturePaths"/>.</summary>
    internal IReadOnlyList<TextureMaps> TextureMaps { get; private set; } = [];
    private bool _initialized;

    public const int Top = 0;
    
    public const int Bottom = 1;
    
    public const int Front = 2;
    
    public const int Back = 3;
    
    public const int Left = 4;
    
    public const int Right = 5;

    public ushort Air => 0;

    public bool IsInitialized => _initialized;

    /// <summary>Finds content relative to the working directory, executable, or app project.</summary>
    public static string ResolveContentRoot(string contentRoot = "Content")
    {
        if (Directory.Exists(contentRoot)) return contentRoot;

        string inBaseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, contentRoot);
        if (Directory.Exists(inBaseDir)) return inBaseDir;

        string inEdwinCraft = Path.Combine(Directory.GetCurrentDirectory(), "EdwinCraft", contentRoot);
        if (Directory.Exists(inEdwinCraft)) return inEdwinCraft;

        string parentEdwinCraft = Path.Combine(Directory.GetCurrentDirectory(), "..", "EdwinCraft", contentRoot);
        if (Directory.Exists(parentEdwinCraft)) return Path.GetFullPath(parentEdwinCraft);

        return contentRoot;
    }

    /// <summary>Loads block definitions and discovers texture paths without creating GPU resources.</summary>
    public void InitializeHeadless(string contentRoot = "Content")
    {
        if (_initialized)
        {
            return;
        }

        string root = ResolveContentRoot(contentRoot);

        if (Directory.Exists(root))
        {
            var (blocks, textures, maps, roles, models, isRemoved) = BlockDefinitionLoader.Load(root);
            TexturePaths = textures.Select(texture => texture.FullPath).ToArray();
            TextureMaps = maps;
            for (ushort i = 0; i < textures.Count; i++)
                _textureLayersByName[textures[i].TextureId] = i;
            _isRemoved = isRemoved;
            RegisterBlocks(blocks, models, isRemoved);
            foreach (var (role, blockName) in roles)
                if (_blockIdByName.TryGetValue(blockName, out ushort roleBlock)) _roles[role] = roleBlock;
        }
        else
        {
            LoadDefaultFallbackBlocks();
        }

        _initialized = true;
    }

    private void LoadDefaultFallbackBlocks()
    {
        _definitions = new List<BlockDefinition>
        {
            new() { Name = "core:air", Layers = new ushort[6], Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tag:air" } },
            new() { Name = "core:dirt", Layers = new ushort[6], Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) },
            new() { Name = "core:grass", Layers = new ushort[6], Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) },
            new() { Name = "core:stone", Layers = new ushort[6], Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) },
            new() { Name = "core:snow", Layers = new ushort[6], Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) }
        };
        _blockIdByName["core:air"] = 0;
        _blockIdByName["core:dirt"] = 1;
        _blockIdByName["core:grass"] = 2;
        _blockIdByName["core:stone"] = 3;
        _blockIdByName["core:snow"] = 4;
        _roles[BlockRoles.Dirt] = 1;
        _roles[BlockRoles.Grass] = 2;
        _roles[BlockRoles.Stone] = 3;
        _roles[BlockRoles.Snow] = 4;
        _roles[BlockRoles.StartingBlock] = 1;
    }

    public void Reset()
    {
        _blockIdByName.Clear();
        _blockIdsByTag.Clear();
        _textureLayersByName.Clear();
        _roles.Clear();
        _definitions.Clear();
        TexturePaths = [];
        Models = new();
        TextureMaps = [];
        _initialized = false;
        _lightEmitters = null;
        _seeThroughBlocks = null;
        _seeThroughTable = _letsLightThrough = _passesLight = null;
        _fluidTable = null;
        _ores = null;
        _tools = null;
        _doorTable = null;
        _shapeTable = null;
        _layeredTable = null;
        _farPlantLayers = null;
    }

    /// <summary>Returns the texture layer for a block face; face indices must be in 0..5.</summary>
    public ushort Get(int blockId, int faceIndex)
    {
        if (!_initialized)
        {
            InitializeHeadless();
        }

        if ((uint)blockId >= _definitions.Count)
        {
            return 0;
        }

        if ((uint)faceIndex >= 6)
        {
            throw new ArgumentOutOfRangeException(nameof(faceIndex), "Face index must be between 0 and 5.");
        }

        return _definitions[blockId].Layers[faceIndex];
    }

    /// <summary>The block's "hardness" property (how long it takes to break); 0 for air and unknown IDs, 1 when a block file has none.</summary>
    public float GetHardness(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Hardness : 0;
    }

    /// <summary>Highest block light level (4 bits in the packed face).</summary>
    public const int MaxLight = 15;

    /// <summary>Light a block gives off, 0..<see cref="MaxLight"/> (block JSON <c>properties.lightEmission</c>).</summary>
    public byte GetLightEmission(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].LightEmission : (byte)0;
    }

    /// <summary>
    /// How strongly each texture layer shines by itself, 0..1: the light of the blocks that show it, or of the models whose file
    /// says that it does (<c>model.shines</c>). A texture that is also
    /// on a block without light does not shine.
    /// </summary>
    internal float[] LayerGlow()
    {
        var glow = new float[TexturePaths.Count];
        var dark = new bool[glow.Length];
        foreach (var block in _definitions)
            foreach (ushort layer in block.Shines.Length > 0 ? block.Shines : block.Layers)
            {
                if (layer >= glow.Length || block.Tags.Contains("tag:air")) continue;
                if (block.LightEmission == 0) dark[layer] = true;
                glow[layer] = Math.Max(glow[layer], block.LightEmission / (float)MaxLight);
            }
        for (int i = 0; i < glow.Length; i++) if (dark[i]) glow[i] = 0;
        return glow;
    }

    /// <summary>How smooth each texture layer is and whether it is metal (<c>properties.smoothness</c>, <c>properties.metal</c>).</summary>
    internal (float Smoothness, float Metal)[] LayerMaterials()
    {
        var materials = new (float Smoothness, float Metal)[TexturePaths.Count];
        foreach (var block in _definitions)
            foreach (ushort layer in block.Layers)
                if (layer < materials.Length && block.Smoothness > materials[layer].Smoothness) materials[layer] = (block.Smoothness, block.Metal);
        return materials;
    }

    private OreVein[]? _ores;
    /// <summary>Blocks that generate as veins in stone (block JSON <c>"ore"</c>), in block ID order.</summary>
    public IReadOnlyList<OreVein> Ores
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _ores ??= _definitions.Where(d => d.Ore != null).Select(d => d.Ore!).ToArray();
        }
    }

    private Tool[]? _tools;
    /// <summary>All tools (block JSON <c>properties.tool</c>), in ID order.</summary>
    public IReadOnlyList<Tool> Tools
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _tools ??= _definitions.Where(d => d.Tool != null).Select(d => d.Tool!).ToArray();
        }
    }

    /// <summary>The room an item takes in a backpack or a chest.</summary>
    public ItemShape ItemShapeOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Item : new ItemShape(1, 1, ItemShape.DefaultStack);
    }

    private Player.ItemRules? _itemRules;
    /// <summary>What inventories have to know: sizes, what the bar takes, and a place for every kind of tool there is, mods' included.</summary>
    public Player.ItemRules ItemRules => _itemRules ??= new(ItemShapeOf, CanHold,
        [.. Tools.Select(tool => tool.Kind).Distinct().Order(StringComparer.Ordinal)], id => Tools.FirstOrDefault(tool => tool.Id == id)?.Kind);

    /// <summary>Whether an ID can stand in the world: it is known and neither a <see cref="Tool"/> nor a material like an ingot (<c>properties.carriedOnly</c>). Air can, since that is how a block is broken.</summary>
    public bool CanStand(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count && !_definitions[blockId].CarriedOnly;
    }

    private ushort[]? _seeThroughBlocks;
    /// <summary>
    /// IDs of blocks you can look through (fluids and <c>properties.seeThrough</c>, like glass): meshing keeps the faces
    /// behind them and the terrain shader cuts out their transparent texels.
    /// </summary>
    public ReadOnlySpan<ushort> SeeThroughBlocks => SeeThroughIdArray;

    // The same as an array (one instance until Reset, so per-array scan caches stay valid) and as a table by ID.
    internal ushort[] SeeThroughIdArray
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _seeThroughBlocks ??= Enumerable.Range(0, _definitions.Count)
                .Where(id => _definitions[id].SeeThrough).Select(id => (ushort)id).ToArray();
        }
    }

    private bool[]? _seeThroughTable;
    internal bool[] SeeThroughTable
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _seeThroughTable ??= _definitions.Select(d => d.SeeThrough).ToArray();
        }
    }

    /// <summary>By ID: whether something in or behind the block's cell could be seen. Rather true than false; air is.</summary>
    internal bool[] ViewTable() => [.. Enumerable.Range(0, BlockCount).Select(id => IsSeeThrough((ushort)id) || IsTransparent((ushort)id))];

    private bool[]? _letsLightThrough;
    /// <summary>By ID: whether sun rays pass the block. Slabs, doors and small things only look see-through to the mesher.</summary>
    internal bool[] LetsLightThrough
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _letsLightThrough ??= [.. Enumerable.Range(0, _definitions.Count)
                .Select(id => _definitions[id].SeeThrough && (Models.Has((ushort)id) || ShapeOf((ushort)id) == BlockShape.Whole && !IsDoor((ushort)id)))];
        }
    }

    private bool[]? _passesLight;
    /// <summary>By ID: whether light of the sky and of lanterns gets through the block's cell; air is one of those.</summary>
    internal bool[] PassesLight => _passesLight ??= [.. Enumerable.Range(0, BlockCount).Select(id => id == 0 || IsSeeThrough((ushort)id))];

    private ushort[]? _doorTable;
    // By ID: the block a door turns into when used, 0 for everything that is no door.
    private ushort[] DoorTable
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _doorTable ??= _definitions.Select(d => d.Door is { } other && _blockIdByName.TryGetValue(other, out ushort id) ? id : (ushort)0).ToArray();
        }
    }

    /// <summary>Whether a block is half a door (see <see cref="Door"/>): the closed one is solid, the open one is not.</summary>
    public bool IsDoor(ushort blockId) => OtherDoor(blockId) != 0;

    /// <summary>What a door turns into when it is used (<c>properties.door</c>); 0 for other blocks.</summary>
    public ushort OtherDoor(ushort blockId) => DoorTable is var table && blockId < table.Length ? table[blockId] : (ushort)0;

    /// <summary>In <see cref="FarPlantLayers"/>: the block shows its own textures.</summary>
    internal const ushort NoLayer = ushort.MaxValue;
    private ushort[]? _farPlantLayers;
    /// <summary>
    /// By ID: the texture that plants with a ground color (<see cref="BlockModels.GroundOf"/>) show on their cubes in far terrain,
    /// where their own would have holes to look through: the one that covers most of the model or, where the plants are sparse, the field's.
    /// </summary>
    internal ushort[] FarPlantLayers
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            if (_farPlantLayers != null) return _farPlantLayers;
            var layers = new ushort[_definitions.Count];
            ushort soil = GetRoleBlock(BlockRoles.Field);
            for (int id = 0; id < layers.Length; id++)
                layers[id] = Models.GroundOf((ushort)id) >> 28 is var cover and > 0
                    ? cover < 8 && soil != 0 ? Get(soil, Top) : TextureLayer(Models.Of((ushort)id)!.Model.MainTexture) : NoLayer;
            return _farPlantLayers = layers;
        }
    }

    private bool[]? _layeredTable;
    /// <summary>By ID: whether faces between two blocks of this kind are kept (<c>properties.layered</c>).</summary>
    internal bool[] LayeredTable
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _layeredTable ??= _definitions.Select(d => d.Layered).ToArray();
        }
    }

    /// <summary>What a block turns into by itself, or null.</summary>
    public SlowChange? SlowChangeOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Becomes : null;
    }

    /// <summary>How fast the block on top of this one changes by itself (<c>properties.pace</c>).</summary>
    public float GetPace(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Pace : 1;
    }

    /// <summary>How much faster plants near this block grow (<c>properties.pollinates</c>).</summary>
    public float GetPollination(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Pollinates : 1;
    }

    /// <summary>What a block gives to a player who uses it (<c>properties.gives</c>), or null.</summary>
    public BlockGift? GiftOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Gift : null;
    }

    /// <summary>The dry and the wet form of a field (<c>properties.wet</c>), asked for either of them; null for other blocks.</summary>
    public (ushort Dry, ushort Wet)? MoistureOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Moisture : null;
    }

    /// <summary>What a broken block gives instead of itself, or null.</summary>
    public IReadOnlyList<BlockDrop>? DropsOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Drops : null;
    }

    /// <summary>The plant that seeds grow into (<c>properties.sows</c>), in its first stage; 0 for what is no seed.</summary>
    public ushort PlantOf(ushort seed)
    {
        if (!_initialized) InitializeHeadless();
        return seed < _definitions.Count ? _definitions[seed].Plant : (ushort)0;
    }

    /// <summary>For a sapling of a fruit tree the fruit (<c>properties.bears</c>), else null.</summary>
    public string? FruitOfSapling(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Bears : null;
    }

    /// <summary>What a plant on a field, in any stage, was sown with; 0 for other blocks.</summary>
    public ushort SeedOf(ushort plant)
    {
        if (!_initialized) InitializeHeadless();
        return plant < _definitions.Count ? _definitions[plant].Seed : (ushort)0;
    }

    private BlockShape[]? _shapeTable;
    /// <summary>By ID: the part of its cell a block fills.</summary>
    internal BlockShape[] ShapeTable
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _shapeTable ??= _definitions.Select(d => d.Shape).ToArray();
        }
    }

    /// <summary>The part of its cell a block fills.</summary>
    public BlockShape ShapeOf(ushort blockId) => ShapeTable is var table && blockId < table.Length ? table[blockId] : BlockShape.Whole;

    /// <summary>The slab a block is, with its other half and the whole block, or null.</summary>
    public Slab? SlabOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Slab : null;
    }

    /// <summary>The stairs a block is, with its other directions, or null.</summary>
    public Stairs? StairsOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Stairs : null;
    }

    /// <summary>The ways a block like a torch can be fixed, asked for any of them, or null for other blocks.</summary>
    public Mount? MountOf(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Mount : null;
    }

    /// <summary>
    /// Whether something can be fixed (<see cref="Mount"/>) to the side of a block that points to (x, y, z): that side must be solid
    /// and reach the border of the cell, a wall all over.
    /// </summary>
    public bool Holds(ushort blockId, int x, int y, int z)
    {
        if (!IsSolid(blockId) || IsDoor(blockId) || MountOf(blockId) != null) return false;
        int face = y > 0 ? Top : y < 0 ? Bottom : z > 0 ? Front : z < 0 ? Back : x < 0 ? Left : Right;
        int side = BlockShapes.ShapeSide(ShapeOf(blockId), face);
        return y != 0 ? side != 0 : side == 15;
    }

    private bool[]? _fluidTable;
    /// <summary>Which block IDs are fluids (tagged <c>tag:fluid</c>): bodies swim in them, the crosshair looks through them.</summary>
    public bool[] FluidTable
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _fluidTable ??= _definitions.Select(d => d.IsFluid).ToArray();
        }
    }

    /// <summary>Whether a block is a fluid (see <see cref="FluidTable"/>).</summary>
    public bool IsFluid(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count && _definitions[blockId].IsFluid;
    }

    /// <summary>Half hearts per second that touching the block costs a walking player (<c>properties.contactDamage</c>).</summary>
    public float GetContactDamage(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].ContactDamage : 0;
    }

    /// <summary>Half hearts eating the block gives back (<c>properties.food</c>); 0 when it is not food.</summary>
    public float GetFood(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Food : 0;
    }

    /// <summary>Seconds one of the block keeps a furnace burning (<c>properties.fuel</c>); 0 when it does not burn.</summary>
    public float GetFuel(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Fuel : 0;
    }

    /// <summary>The block a player gets for breaking this one (<c>properties.gives</c>); the block itself when its file names none.</summary>
    public ushort GetGiven(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count && _definitions[blockId].Gives is { } name && _blockIdByName.TryGetValue(name, out ushort id) ? id : blockId;
    }

    /// <summary>Whether animals eat the block: food, and what only they like (<c>tag:fodder</c>).</summary>
    public bool IsFodder(ushort blockId) => GetFood(blockId) > 0 || HasTag(blockId, "tag:fodder");

    private Dictionary<ushort, (ushort Fluid, ushort Empty)>? _buckets;
    // Full buckets (properties.bucket) whose fluid and empty bucket exist.
    private Dictionary<ushort, (ushort Fluid, ushort Empty)> FullBuckets
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            if (_buckets != null) return _buckets;
            var buckets = new Dictionary<ushort, (ushort, ushort)>();
            for (int id = 1; id < _definitions.Count; id++)
                if (_definitions[id].Bucket is var (fluidName, emptyName) && _blockIdByName.TryGetValue(fluidName, out ushort fluid)
                    && _blockIdByName.TryGetValue(emptyName, out ushort empty)) buckets[(ushort)id] = (fluid, empty);
            return _buckets = buckets;
        }
    }

    /// <summary>What a full bucket pours out and what is left of it then; null for everything else.</summary>
    public (ushort Fluid, ushort Empty)? GetBucket(ushort blockId) => FullBuckets.TryGetValue(blockId, out var bucket) ? bucket : null;

    /// <summary>Whether the item is a bucket, full or empty.</summary>
    public bool IsBucket(ushort blockId) => blockId != 0 && (FullBuckets.ContainsKey(blockId) || FullBuckets.Values.Any(b => b.Empty == blockId));

    /// <summary>Whether a player can have it in the hand: what can stand in the world, and buckets. Tools work from their equipment place.</summary>
    public bool CanHold(ushort blockId) => CanStand(blockId) || IsBucket(blockId);

    /// <summary>What an empty bucket becomes with a fluid in it; 0 when it cannot hold that.</summary>
    public ushort FilledBucket(ushort empty, ushort fluid) => FullBuckets.FirstOrDefault(b => b.Value == (fluid, empty)).Key;

    /// <summary>Largest <c>properties.flow</c>: a spill must stay smaller than a body that counts as endless.</summary>
    public const int MaxFlowRange = 7;

    /// <summary>How many blocks a fluid spreads over a floor (<c>properties.flow</c>); 0 when it does not flow.</summary>
    public int GetFlowRange(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].FlowRange : 0;
    }

    /// <summary>Seconds a flowing fluid takes for each block (<c>properties.flowSeconds</c>).</summary>
    public float GetFlowSeconds(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].FlowSeconds : 0;
    }

    /// <summary>Whether a block is see-through (see <see cref="SeeThroughBlocks"/>).</summary>
    public bool IsSeeThrough(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count && _definitions[blockId].SeeThrough;
    }

    private ushort[]? _lightEmitters;
    /// <summary>IDs of all blocks that give off light (usually very few, so span searches stay vectorized).</summary>
    public ReadOnlySpan<ushort> LightEmitters
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _lightEmitters ??= Enumerable.Range(0, _definitions.Count)
                .Where(id => _definitions[id].LightEmission > 0).Select(id => (ushort)id).ToArray();
        }
    }

    public ushort GetBlockId(string blockName)
    {
        if (!_initialized)
        {
            InitializeHeadless();
        }

        string normalized = NormalizeId(blockName);
        if (!_blockIdByName.TryGetValue(normalized, out ushort id))
        {
            throw new KeyNotFoundException($"Unknown block '{blockName}'.");
        }

        return id;
    }

    /// <summary>
    /// The water block: the <c>water</c> role, else the first block tagged <c>tag:fluid</c>, or 0 (air) when there is none.
    /// Other fluids (lava) are in <see cref="FluidTable"/>.
    /// </summary>
    public ushort FluidId
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            ushort water = GetRoleBlock(BlockRoles.Water);
            if (water != 0 && _definitions[water].IsFluid) return water;
            for (int i = 1; i < _definitions.Count; i++)
                if (_definitions[i].Tags.Contains("tag:fluid")) return (ushort)i;
            return 0;
        }
    }

    /// <summary>Number of registered blocks, including air at ID 0.</summary>
    public int BlockCount
    {
        get
        {
            if (!_initialized) InitializeHeadless();
            return _definitions.Count;
        }
    }

    /// <summary>Returns the namespaced block name, or null for an unknown ID.</summary>
    public string? GetBlockName(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Name : null;
    }

    /// <summary>Looks up a block ID without throwing for unknown names.</summary>
    public bool TryGetBlockId(string blockName, out ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return _blockIdByName.TryGetValue(NormalizeId(blockName), out blockId);
    }

    public bool HasTag(ushort blockId, string tag)
    {
        if (!_initialized)
        {
            InitializeHeadless();
        }

        if ((uint)blockId >= _definitions.Count)
        {
            return false;
        }

        return _definitions[blockId].Tags.Contains(NormalizeId(tag));
    }

    public IReadOnlyCollection<ushort> GetByTag(string tag)
    {
        if (!_initialized)
        {
            InitializeHeadless();
        }

        string normalized = NormalizeId(tag);
        return _blockIdsByTag.TryGetValue(normalized, out HashSet<ushort>? ids)
            ? ids
            : Array.Empty<ushort>();
    }

    private Func<string, bool> _isRemoved = _ => false;

    /// <summary>Whether a mod took this block away. What is built of several blocks can do without it then.</summary>
    public bool IsRemoved(string name) => _isRemoved(name);

    private void RegisterBlocks(List<(string BlockId, string FullPath, BlockDefinitionLoader.BlockFile Data)> blocks, Dictionary<string, ContentFile> models, Func<string, bool> isRemoved)
    {
        var meshes = new Dictionary<string, BlockModel>(StringComparer.OrdinalIgnoreCase);
        _definitions = new List<BlockDefinition>
        {
            new()
            {
                Name = "core:air",
                Layers = new ushort[6],
                Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tag:air" }
            }
        };
        _blockIdByName["core:air"] = Air;

        foreach (var (blockId, fullPath, block) in blocks)
        {
            ushort id = (ushort)_definitions.Count;
            ushort[] layers = ResolveLayers(blockId, block.Textures!, fullPath);
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (block.Tags != null)
            {
                foreach (string tag in block.Tags)
                {
                    string normalizedTag = NormalizeId(tag);
                    tags.Add(normalizedTag);

                    if (!_blockIdsByTag.TryGetValue(normalizedTag, out HashSet<ushort>? entries))
                    {
                        entries = new HashSet<ushort>();
                        _blockIdsByTag[normalizedTag] = entries;
                    }

                    entries.Add(id);
                }
            }

            BlockModel? model = block.Properties?.Model is { } modelFile ? AddModel(id, blockId, modelFile, models, meshes, fullPath) : null;
            _definitions.Add(new BlockDefinition
            {
                Name = blockId,
                Layers = layers,
                Tags = tags,
                Hardness = block.Properties?.Hardness ?? 1,
                LightEmission = (byte)Math.Clamp(block.Properties?.LightEmission ?? 0, 0, MaxLight),
                DisplayName = string.IsNullOrWhiteSpace(block.Name) ? DefaultDisplayName(blockId) : block.Name.Trim(),
                // Fluids never stop bodies, whatever the file says.
                IsSolid = (block.Properties?.IsSolid ?? true) && !tags.Contains("tag:fluid"),
                IsTransparent = block.Properties?.IsTransparent ?? block.Properties?.Door != null,
                // Around a door leaf and a small block one sees the floor and the walls.
                SeeThrough = model != null || block.Properties?.Door != null || block.Properties?.Small == true || block.Properties?.Low == true || (block.Properties?.SeeThrough ?? tags.Contains("tag:fluid")),
                Door = NormalizeOptional(block.Properties?.Door),
                IsFluid = tags.Contains("tag:fluid"),
                ContactDamage = Math.Max(0, block.Properties?.ContactDamage ?? 0),
                Food = Math.Max(0, block.Properties?.Food ?? 0),
                Smoothness = Math.Clamp(block.Properties?.Smoothness ?? 0, 0, 1),
                Metal = Math.Clamp(block.Properties?.Metal ?? 0, 0, 1),
                Fuel = Math.Max(0, block.Properties?.Fuel ?? 0),
                Hum = NormalizeOptional(block.Properties?.Hum),
                Gives = NormalizeOptional(block.Properties?.Gives),
                Bucket = ReadBucket(block.Properties?.Bucket, fullPath),
                Shape = model != null ? BlockShapes.Around(model.Min, model.Max) : block.Properties?.Small == true ? BlockShape.Small : block.Properties?.Low == true ? BlockShape.LowerHalf : BlockShape.Whole,
                Layered = block.Properties?.Layered ?? false,
                Pace = Math.Max(0, block.Properties?.Pace ?? 1),
                Pollinates = Math.Max(1, block.Properties?.Pollinates ?? 1),
                Sows = NormalizeOptional(block.Properties?.Sows),
                Bears = NormalizeOptional(block.Properties?.Bears),
                Falls = block.Properties?.Falls ?? false,
                FlowRange = Math.Clamp(block.Properties?.Flow ?? 0, 0, MaxFlowRange),
                FlowSeconds = Math.Max(0.05f, block.Properties?.FlowSeconds ?? 0),
                Sound = NormalizeOptional(block.Properties?.Sound),
                Tint = NormalizeOptional(block.Properties?.Tint),
                Blades = ReadBlades(block.Properties?.Blades, fullPath),
                BladeStyle = BladeStyle.From(block.Properties?.BladeStyle, fullPath),
                Scroll = ReadScroll(block.Properties?.Scroll, fullPath),
                Wobble = Math.Clamp(block.Properties?.Wobble ?? 0, 0, MaxWobble),
                Ore = block.Ore == null ? null : OreVein.From(id, blockId, block.Ore, fullPath),
                Tool = block.Properties?.Tool is { } tool ? Tool.From(id, tool, fullPath) : null,
                Item = ItemShape.From(block.Properties?.Item, block.Properties?.Tool != null, fullPath),
                CarriedOnly = block.Properties?.CarriedOnly == true || block.Properties?.Tool != null,
                Shines = [.. (block.Properties?.Model?.Shines ?? []).Select(texture => ResolveTextureId(texture, blockId, "that shines", fullPath))]
            });

            _blockIdByName[blockId] = id;
        }

        // After all files, so that a new slab or new stairs move no other ID.
        foreach (var (blockId, fullPath, block) in blocks)
            if (NormalizeDisplayName(block.Properties?.Slab) is { } name) RegisterSlab(_blockIdByName[blockId], name, fullPath);
        foreach (var (blockId, fullPath, block) in blocks)
            if (NormalizeDisplayName(block.Properties?.Stairs) is { } name) RegisterStairs(_blockIdByName[blockId], name, fullPath);
        foreach (var (blockId, fullPath, block) in blocks)
            if (block.Properties?.Model is { } file && (file.Wall ?? file.Ceiling) != null) RegisterMounts(_blockIdByName[blockId], file, models, meshes, fullPath);
        foreach (var (blockId, fullPath, block) in blocks)
            if (block.Properties is { } properties) ResolveLinks(_definitions[_blockIdByName[blockId]], properties, fullPath, isRemoved);
        for (int id = 1; id < _definitions.Count; id++)
            for (ushort stage = _definitions[id].Plant; stage != 0 && _definitions[stage].Seed == 0; stage = _definitions[stage].Becomes?.Into ?? 0)
                _definitions[stage].Seed = (ushort)id;
    }

    private BlockModel AddModel(ushort id, string blockId, BlockDefinitionLoader.ModelFile file, Dictionary<string, ContentFile> files,
        Dictionary<string, BlockModel> read, string sourcePath) => AddModel(id, blockId, file.Mesh, file.Turns, file, 0, files, read, sourcePath);

    private BlockModel AddModel(ushort id, string blockId, string? name, bool turns, BlockDefinitionLoader.ModelFile file, int quarter,
        Dictionary<string, ContentFile> files, Dictionary<string, BlockModel> read, string sourcePath)
    {
        string mesh = NormalizeOptional(name) ?? throw new InvalidDataException($"{sourcePath}: \"model\" needs a \"mesh\".");
        if (!read.TryGetValue(mesh, out var model))
        {
            if (!files.TryGetValue(mesh, out var found)) throw new InvalidDataException($"{sourcePath}: unknown model '{name}': expected a .glb file named like it in a Models folder.");
            read[mesh] = model = BlockModel.Parse(File.ReadAllBytes(found.Path), found.Path);
        }
        try { Models.Add(id, model, new(mesh, turns, file.Sways, quarter), texture => ResolveTextureId(texture, blockId, $"of the model {mesh}", sourcePath)); }
        catch (InvalidDataException e) { throw new InvalidDataException($"{sourcePath}: {e.Message}", e); }
        if (file.Ground != null) Models.SetGround(id, file.Ground, file.Cover, sourcePath);
        return model;
    }

    // The same block under the ceiling and at the four walls, each with the model for it.
    private void RegisterMounts(ushort standing, BlockDefinitionLoader.ModelFile file, Dictionary<string, ContentFile> files, Dictionary<string, BlockModel> read, string sourcePath)
    {
        var block = _definitions[standing];
        if (block.IsFluid || block.Door != null || block.Falls || block.Plant != 0 || block.Sows != null)
            throw new InvalidDataException($"{sourcePath}: a fluid, a door, seeds or a falling block cannot have a model for walls or the ceiling.");
        ushort hanging = 0, onWall = 0;
        if (NormalizeOptional(file.Ceiling) is { } ceiling) hanging = Register("_hanging", ceiling, 0, BlockShapes.UnderCeiling);
        if (NormalizeOptional(file.Wall) is { } wall)
        {
            string[] suffixes = ["_wall_plus_x", "_wall_minus_x", "_wall_plus_z", "_wall_minus_z"];
            for (int side = 0; side < suffixes.Length; side++)
            {
                int at = side;
                ushort id = Register(suffixes[side], wall, Mount.Quarters[side], (min, max) => BlockShapes.AtWall(min, max, at));
                if (side == 0) onWall = id;
            }
        }
        var mount = new Mount(standing, hanging, onWall);
        foreach (ushort id in new[] { standing, hanging }.Concat(Enumerable.Range(onWall, onWall == 0 ? 0 : 4).Select(id => (ushort)id)))
            if (id != 0) _definitions[id].Mount = mount;

        ushort Register(string suffix, string mesh, int quarter, Func<System.Numerics.Vector3, System.Numerics.Vector3, BlockShape> shapeOf)
        {
            string name = block.Name + suffix;
            ushort id = (ushort)_definitions.Count;
            if (!_blockIdByName.TryAdd(name, id)) throw new InvalidDataException($"{sourcePath}: its model needs the name '{name}', which another block has.");
            var model = AddModel(id, block.Name, mesh, false, file, quarter, files, read, sourcePath);
            _definitions.Add(block with { Name = name, Tags = TagsOfPart(block, id), Shape = shapeOf(model.Min, model.Max), Ore = null });
            return id;
        }
    }

    // What is made of a block in another form has its tags, but is not what a new player holds.
    private HashSet<string> TagsOfPart(BlockDefinition whole, ushort id)
    {
        var tags = new HashSet<string>(whole.Tags, StringComparer.OrdinalIgnoreCase) { Player.Hotbar.NotOnStartingBarTag };
        foreach (string tag in tags)
        {
            if (!_blockIdsByTag.TryGetValue(tag, out var entries)) _blockIdsByTag[tag] = entries = new();
            entries.Add(id);
        }
        return tags;
    }

    // Other blocks a block file names.
    private void ResolveLinks(BlockDefinition definition, BlockDefinitionLoader.BlockProperties properties, string sourcePath, Func<string, bool> isRemoved)
    {
        ushort Named(string? name, string property) => name != null && _blockIdByName.TryGetValue(NormalizeId(name), out ushort id) && id != 0 ? id
            : throw new InvalidDataException($"{sourcePath}: \"{property}\" names the unknown block '{name}'.");
        // What a mod took away: whatever leads there leads nowhere now.
        bool Gone(string? name) => name != null && isRemoved(NormalizeId(name));
        if (definition.Sows is { } plant && !Gone(plant)) definition.Plant = Named(plant, "sows");
        if (properties.Wet != null && !Gone(properties.Wet))
        {
            ushort wet = Named(properties.Wet, "wet");
            definition.Moisture = _definitions[wet].Moisture = (_blockIdByName[definition.Name], wet);
        }
        if (properties.Becomes is { } next && !Gone(next.Block))
        {
            if (!(next.Seconds > 0) || string.IsNullOrWhiteSpace(next.Over))
                throw new InvalidDataException($"{sourcePath}: \"becomes\" needs \"seconds\" above 0 and a tag \"over\".");
            definition.Becomes = new SlowChange(Named(next.Block, "becomes"), next.Seconds, NormalizeId(next.Over), next.Near == null ? null : NormalizeId(next.Near));
        }
        if (properties.Gift is { } gift && !Gone(gift.Block) && !Gone(gift.Into) && !Gone(gift.Leaves))
            definition.Gift = new BlockGift(Named(gift.Block, "gift"), Named(gift.Into, "gift"), Named(gift.Leaves, "gift"));
        if (properties.Drops is { } drops)
            definition.Drops = drops.Where(d => !Gone(d.Block)).Select(d => d.Count is >= 1 and <= Player.Inventory.MaxCount
                ? new BlockDrop(Named(d.Block, "drops"), d.Count, Math.Clamp(d.Chance, 0, 1))
                : throw new InvalidDataException($"{sourcePath}: \"drops\" needs counts of 1 to {Player.Inventory.MaxCount}.")).ToArray();
    }

    private void RegisterSlab(ushort full, string displayName, string sourcePath)
    {
        ushort top = (ushort)_definitions.Count, bottom = (ushort)(top + 1);
        var slab = new Slab(full, bottom, top);
        RegisterPart(full, "slab", "_slab_top", displayName, BlockShape.UpperHalf, sourcePath, d => d with { Slab = slab });
        RegisterPart(full, "slab", "_slab", displayName, BlockShape.LowerHalf, sourcePath, d => d with { Slab = slab });
    }

    private void RegisterStairs(ushort full, string displayName, string sourcePath)
    {
        var stairs = new Stairs((ushort)_definitions.Count);
        // The last one is what players hold, so it has the plain name.
        foreach (var (suffix, shape) in new[] { ("_stairs_plus_x", BlockShape.StairsPlusX), ("_stairs_minus_x", BlockShape.StairsMinusX),
                     ("_stairs_plus_z", BlockShape.StairsPlusZ), ("_stairs", BlockShape.StairsMinusZ) })
            RegisterPart(full, "stairs", suffix, displayName, shape, sourcePath, d => d with { Stairs = stairs });
    }

    // A block made of part of another one, with its textures and properties.
    private void RegisterPart(ushort full, string property, string suffix, string displayName, BlockShape shape, string sourcePath,
        Func<BlockDefinition, BlockDefinition> complete)
    {
        var whole = _definitions[full];
        if (whole.IsFluid || whole.Door != null || Models.Has(full) || whole.Shape != BlockShape.Whole || whole.Falls && property != "slab")
            throw new InvalidDataException($"{sourcePath}: a fluid, a door or a small block cannot have \"{property}\", nor a falling block stairs.");
        string name = whole.Name + suffix;
        ushort id = (ushort)_definitions.Count;
        if (!_blockIdByName.TryAdd(name, id))
            throw new InvalidDataException($"{sourcePath}: \"{property}\" needs the name '{name}', which another block has.");
        var tags = TagsOfPart(whole, id);
        _definitions.Add(complete(whole with
        {
            Name = name,
            DisplayName = displayName,
            Tags = tags,
            // Beside it one sees the blocks around it; grass goes on growing under a slab that hangs above it.
            SeeThrough = true,
            IsTransparent = shape == BlockShape.UpperHalf || whole.IsTransparent,
            Ore = null,
            // Two slabs from one block must not burn twice as long.
            Fuel = 0,
            Hum = null,
            Gift = null,
            // The whole block's drops would make two of it out of two halves.
            Drops = null,
            Becomes = null,
            Sows = null,
            Bucket = null,
            Shape = shape
        }));
    }

    private static (string, string)? ReadBucket(BlockDefinitionLoader.BucketFile? file, string sourcePath) => file == null ? null
        : NormalizeOptional(file.Fluid) is { } fluid && NormalizeOptional(file.Empty) is { } empty ? (fluid, empty)
        : throw new InvalidDataException($"{sourcePath}: \"bucket\" needs a \"fluid\" and an \"empty\" bucket.");

    private ushort[] ResolveLayers(string blockId, BlockDefinitionLoader.BlockTextureFaces textures, string sourcePath)
    {
        return new ushort[]
        {
            ResolveTextureId(textures.Top ?? textures.Sides, blockId, "top", sourcePath),
            ResolveTextureId(textures.Bottom ?? textures.Sides, blockId, "bottom", sourcePath),
            ResolveTextureId(textures.Front ?? textures.Sides, blockId, "front", sourcePath),
            ResolveTextureId(textures.Back ?? textures.Sides, blockId, "back", sourcePath),
            ResolveTextureId(textures.Left ?? textures.Sides, blockId, "left", sourcePath),
            ResolveTextureId(textures.Right ?? textures.Sides, blockId, "right", sourcePath)
        };
    }

    private ushort ResolveTextureId(string? textureName, string blockId, string faceName, string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(textureName))
        {
            throw new InvalidDataException($"Missing texture for {blockId} face {faceName} in {sourcePath}");
        }

        string normalized = NormalizeId(textureName);
        if (!_textureLayersByName.TryGetValue(normalized, out ushort layer))
            throw new InvalidDataException(
                $"Unknown texture '{textureName}' for {blockId} face {faceName} in {sourcePath}: expected a PNG named like it in a Textures folder.");
        return layer;
    }

    /// <summary>The number of a block texture, by its full name ("core:dirt").</summary>
    public ushort TextureLayer(string name) => _textureLayersByName.TryGetValue(NormalizeId(name), out ushort layer) ? layer : throw new InvalidDataException($"Unknown texture '{name}'.");

    private static string? NormalizeDisplayName(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    /// <summary>"core:tree_log" becomes "tree log" when a block file has no "name".</summary>
    private static string DefaultDisplayName(string blockId) => blockId[(blockId.IndexOf(':') + 1)..].Replace('_', ' ');

    /// <summary>The block that does an engine job (see <see cref="BlockRoles"/>), from roles.json; 0 (air) when no block does it.</summary>
    public ushort GetRoleBlock(string role)
    {
        if (!_initialized) InitializeHeadless();
        return _roles.GetValueOrDefault(role);
    }

    /// <summary>Like <see cref="GetRoleBlock"/>, but a missing role is an error, for jobs the engine cannot do without.</summary>
    public ushort RequireRoleBlock(string role)
    {
        ushort id = GetRoleBlock(role);
        if (id == 0)
            throw new InvalidDataException(
                $"No block has the role '{role}': name one in Content/<Namespace>/Blocks/{BlockDefinitionLoader.RolesFileName}.");
        return id;
    }

    /// <summary>Whether bodies collide with the block (block JSON <c>properties.isSolid</c>, default true); false for air, fluids and unknown IDs.</summary>
    public bool IsSolid(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId != 0 && blockId < _definitions.Count && _definitions[blockId].IsSolid;
    }

    /// <summary>Whether light passes through the block (<c>properties.isTransparent</c>), so grass under it stays grass; true for air.</summary>
    public bool IsTransparent(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId == 0 || (blockId < _definitions.Count && _definitions[blockId].IsTransparent);
    }

    /// <summary>Whether the block drops while there is air under it (<c>properties.falls</c>).</summary>
    public bool Falls(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count && _definitions[blockId].Falls;
    }

    /// <summary>The block's sound material (<c>properties.sound</c>, lowercase), or null when the file names none.</summary>
    public string? GetSoundMaterial(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Sound : null;
    }

    /// <summary>The loop heard near the block for as long as it is there (<c>properties.hum</c>, a file in Sounds), or null.</summary>
    public string? GetHum(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Hum : null;
    }

    /// <summary>The colour tint the shader gives the block's top texture (<c>properties.tint</c>: "grass" or "leaves"), or null.</summary>
    public string? GetTint(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        return blockId < _definitions.Count ? _definitions[blockId].Tint : null;
    }

    /// <summary>The first block with this tint, or 0 when none has it.</summary>
    /// <summary>Largest <c>wobble</c> a block may ask for (texture widths), so texels never sway into a neighbour face.</summary>
    public const float MaxWobble = 0.25f;

    private static System.Numerics.Vector2 ReadScroll(float[]? scroll, string path)
    {
        if (scroll == null) return default;
        if (scroll.Length != 2 || !float.IsFinite(scroll[0]) || !float.IsFinite(scroll[1]))
            throw new InvalidDataException($"{path}: \"scroll\" must be two finite numbers [u, v].");
        return new System.Numerics.Vector2(scroll[0], scroll[1]);
    }

    /// <summary>Highest blades of grass a block may ask for.</summary>
    public const float MaxBlades = 2;

    private static System.Numerics.Vector2 ReadBlades(float[]? blades, string path)
    {
        if (blades == null) return default;
        if (blades.Length != 2 || !(blades[0] >= 0 && blades[1] >= blades[0] && blades[1] <= MaxBlades))
            throw new InvalidDataException($"{path}: \"blades\" must be two heights [low, high] up to {MaxBlades} blocks.");
        return new System.Numerics.Vector2(blades[0], blades[1]);
    }

    /// <summary>A top texture on which blades of grass stand, and how high they are where it grows worst and best.</summary>
    public readonly record struct GrassTop(ushort Layer, float Low, float High, bool Tinted, BladeStyle Style);

    /// <summary>The tops with blades (<c>properties.blades</c>), one for each texture.</summary>
    public IReadOnlyList<GrassTop> GrassTops()
    {
        if (!_initialized) InitializeHeadless();
        return [.. _definitions.Where(d => d.Blades.Y > 0).Select(d => new GrassTop(d.Layers[BlockDefinitionLoader.Top], d.Blades.X, d.Blades.Y, string.Equals(d.Tint, "grass", StringComparison.OrdinalIgnoreCase), d.BladeStyle))
            .DistinctBy(t => t.Layer)];
    }

    /// <summary>One animated texture layer for the terrain shader: scroll speed (texture widths per second) and wobble.</summary>
    public readonly record struct TextureAnimation(ushort Layer, System.Numerics.Vector2 Scroll, float Wobble);

    /// <summary>
    /// Texture layers of blocks with <c>scroll</c> or <c>wobble</c> (each layer once, first block wins), for the terrain
    /// shader's moving textures.
    /// </summary>
    public IReadOnlyList<TextureAnimation> TextureAnimations()
    {
        if (!_initialized) InitializeHeadless();
        var result = new List<TextureAnimation>();
        var seen = new HashSet<ushort>();
        foreach (var d in _definitions)
        {
            if (d.Scroll == default && d.Wobble == 0) continue;
            // Of a model only the flame moves.
            foreach (ushort layer in d.Shines.Length > 0 ? d.Shines : d.Layers)
                if (seen.Add(layer)) result.Add(new TextureAnimation(layer, d.Scroll, d.Wobble));
        }
        return result;
    }

    public ushort FirstWithTint(string tint)
    {
        if (!_initialized) InitializeHeadless();
        for (int i = 1; i < _definitions.Count; i++)
            if (string.Equals(_definitions[i].Tint, tint, StringComparison.OrdinalIgnoreCase)) return (ushort)i;
        return 0;
    }

    /// <summary>
    /// The name players see: the chosen language's text "block.&lt;namespace:name&gt;", else the block JSON's <c>"name"</c>,
    /// else the short registry name.
    /// </summary>
    public string GetDisplayName(ushort blockId)
    {
        if (!_initialized) InitializeHeadless();
        if (blockId >= _definitions.Count) return "?";
        if (_definitions[blockId].Mount is { } mount) blockId = mount.Standing;
        if (Content.UiText.Own("block." + _definitions[blockId].Name) is { } translated) return translated;
        string name = _definitions[blockId].DisplayName;
        return name.Length > 0 ? name : DefaultDisplayName(_definitions[blockId].Name);
    }

    private static string NormalizeId(string value)
    {
        return value.Trim().ToLowerInvariant();
    }

    public void Dispose()
    {
        Reset();
    }
}