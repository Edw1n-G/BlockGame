using EdwinCraft.Core.Engine;
using System.Text.Json;

namespace EdwinCraft.Core.Blocks;

/// <summary>Queries the active engine's block registry, with a fallback registry when no context is active.</summary>
public static class BlockDefinitionLoader
{
    internal sealed class BlockFile
    {
        public string? Name { get; set; }
        public List<string>? Tags { get; set; }
        public BlockTextureFaces? Textures { get; set; }
        public BlockProperties? Properties { get; set; }
        /// <summary>Veins of this block replace stone during generation (see <see cref="OreVein"/>).</summary>
        public OreFile? Ore { get; set; }
    }

    internal sealed class OreFile
    {
        public float VeinsPerChunk { get; set; } = 1;
        public int VeinSize { get; set; } = 6;
        public int MinY { get; set; } = int.MinValue;
        public int MaxY { get; set; } = int.MaxValue;
        /// <summary>Decides where the veins lie; taken from the block's name when left out.</summary>
        public int? Seed { get; set; }
    }

    internal sealed class ToolFile
    {
        public string? Kind { get; set; }
        public float Speed { get; set; }
        /// <summary>Blocks it breaks before it is worn out; 0 (the default) for a tool that lasts.</summary>
        public int Uses { get; set; }
    }

    internal sealed class SlowChangeFile
    {
        public string? Block { get; set; }
        public float Seconds { get; set; }
        public string? Over { get; set; }
        /// <summary>A tag some block close by must have, too.</summary>
        public string? Near { get; set; }
    }

    internal sealed class GiftFile
    {
        public string? Block { get; set; }
        public string? Into { get; set; }
        public string? Leaves { get; set; }
    }

    internal sealed class DropFile
    {
        public string? Block { get; set; }
        public int Count { get; set; } = 1;
        public float Chance { get; set; } = 1;
    }

    internal sealed class BlockProperties
    {
        public float Hardness { get; set; } = 1;
        /// <summary>Makes this a tool, which is carried but never placed (see <see cref="Blocks.Tool"/>).</summary>
        public ToolFile? Tool { get; set; }
        /// <summary>Makes this a material (an ingot): carried, crafted with and stored, but never placed.</summary>
        public bool CarriedOnly { get; set; }
        public float LightEmission { get; set; }
        /// <summary>Whether bodies collide with the block; fluids are never solid.</summary>
        public bool? IsSolid { get; set; }
        /// <summary>Whether light passes through (grass under it stays grass). Meshing treats the block as opaque unless <see cref="SeeThrough"/>.</summary>
        public bool? IsTransparent { get; set; }
        /// <summary>
        /// Whether you can look through the block (glass): neighbours keep their faces, texture pixels with alpha below
        /// one half are cut out. Fluids are see-through unless the file sets this to false (lava).
        /// </summary>
        public bool? SeeThrough { get; set; }
        /// <summary>Damage in half hearts per second to a walking player whose body touches the block (lava).</summary>
        public float ContactDamage { get; set; }
        /// <summary>Whether the block drops down while there is air under it (sand).</summary>
        public bool Falls { get; set; }
        /// <summary>
        /// Makes the block a door and names the block it turns into when used: the closed one (solid) names the open one
        /// (not solid) and the other way round. A door is two blocks high and drawn as a leaf (see <see cref="Door"/>).
        /// </summary>
        public string? Door { get; set; }
        /// <summary>
        /// Gives the block two halves (<c>id_slab</c>, <c>id_slab_top</c>) with its textures and properties, and names them
        /// for the player ("Stone Slab"); see <see cref="Blocks.Slab"/>.
        /// </summary>
        public string? Slab { get; set; }
        /// <summary>
        /// Gives the block stairs in four directions (<c>id_stairs</c> and three with the side of their step) and names them for
        /// the player ("Stone Stairs"); see <see cref="Blocks.Stairs"/>.
        /// </summary>
        public string? Stairs { get; set; }
        /// <summary>Makes the block a small box on the floor of its cell (<see cref="BlockShape.Small"/>), with the middle of its textures.</summary>
        public bool Small { get; set; }
        /// <summary>Fills only the lower half of the cell, like a slab (young plants).</summary>
        public bool Low { get; set; }
        /// <summary>For see-through blocks that stand close together, like stalks: faces between two of the same kind are kept, too.</summary>
        public bool Layered { get; set; }
        /// <summary>Seeds: the plant that grows when this is placed on dirt, grass or a field.</summary>
        public string? Sows { get; set; }
        /// <summary>What the block turns into by itself, in how many seconds and over which tag (see <see cref="SlowChange"/>).</summary>
        public SlowChangeFile? Becomes { get; set; }
        /// <summary>How fast the block on top of this one changes (<see cref="Becomes"/>): 2 is twice as fast.</summary>
        public float Pace { get; set; } = 1;
        /// <summary>How fast plants near this block grow: 1.5 is half again as fast (bees).</summary>
        public float Pollinates { get; set; } = 1;
        /// <summary>What a player gets who uses the block with a certain thing in the hand (see <see cref="BlockGift"/>).</summary>
        public GiftFile? Gives { get; set; }
        /// <summary>For saplings: the fruit its tree shall have.</summary>
        public string? Bears { get; set; }
        /// <summary>For fields: the block this one is while there is water near it.</summary>
        public string? Wet { get; set; }
        /// <summary>What a walking player gets for breaking the block, instead of the block itself.</summary>
        public List<DropFile>? Drops { get; set; }
        /// <summary>Half hearts a hurt player gets back for eating the block; 0 (the default) for what is not food.</summary>
        public float Food { get; set; }
        /// <summary>How clearly the block mirrors the sky and the sun, 0 (the default, not at all) to 1 (like a mirror).</summary>
        public float Smoothness { get; set; }
        /// <summary>1 for metal, which mirrors in its own color; 0 (the default) for everything else.</summary>
        public float Metal { get; set; }
        /// <summary>Seconds one of the block keeps a furnace burning; 0 (the default) for what does not burn in one.</summary>
        public float Fuel { get; set; }
        /// <summary>A loop in Sounds that is heard near the block for as long as it is there; none when absent.</summary>
        public string? Hum { get; set; }
        /// <summary>The block a player gets for breaking this one, when it is not the block itself (a burning furnace gives a cold one).</summary>
        public string? Gives { get; set; }
        /// <summary>Makes it a full bucket: the fluid it pours out and the empty bucket that is left.</summary>
        public BucketFile? Bucket { get; set; }
        /// <summary>How many blocks a fluid spreads over a floor when it runs into a gap; 0 (the default) keeps it still.</summary>
        public int Flow { get; set; }
        /// <summary>Seconds a fluid with <see cref="Flow"/> takes for each block.</summary>
        public float FlowSeconds { get; set; } = 0.2f;
        /// <summary>Sound material for steps and breaking: stone, wood, leaves, snow or dirt (the default).</summary>
        public string? Sound { get; set; }
        /// <summary>Colour tint the terrain shader gives the top texture: "grass" or "leaves"; none when absent.</summary>
        public string? Tint { get; set; }
        /// <summary>Texture scroll in texture widths per second, [u, v] (flowing water, lava); none when absent.</summary>
        public float[]? Scroll { get; set; }
        /// <summary>How far, in texture widths, the terrain shader sways the block's texels over time (ripples); 0 for none.</summary>
        public float Wobble { get; set; }
    }

    internal sealed class BucketFile
    {
        public string? Fluid { get; set; }
        public string? Empty { get; set; }
    }

    internal sealed class BlockTextureFaces
    {
        public string? Top { get; set; }
        public string? Bottom { get; set; }
        public string? Front { get; set; }
        public string? Back { get; set; }
        public string? Left { get; set; }
        public string? Right { get; set; }
        public string? Sides { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// File in a namespace's Blocks folder that names the block for each engine role (see <see cref="BlockRoles"/>)
    /// instead of defining a block.
    /// </summary>
    public const string RolesFileName = "roles.json";

    internal static (List<(string BlockId, string FullPath, BlockFile Data)> Blocks,
        List<(string TextureId, string FullPath)> Textures,
        Dictionary<string, string> Roles) Load(string root)
    {
        var blockFiles = new List<(string Id, string FullPath)>();
        var textures = new List<(string TextureId, string FullPath)>();
        var roles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // "core" first, then the other namespaces by name, so a later namespace's roles.json can reassign a role.
        var namespaceDirs = Directory.EnumerateDirectories(root)
            .OrderBy(dir => Path.GetFileName(dir).Equals("core", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(dir => Path.GetFileName(dir).ToLowerInvariant(), StringComparer.Ordinal);
        foreach (string namespaceDir in namespaceDirs)
        {
            string namespaceName = Path.GetFileName(namespaceDir).ToLowerInvariant();
            string blocksDir = Path.Combine(namespaceDir, "Blocks");
            if (Directory.Exists(blocksDir))
            {
                foreach (string file in Directory.EnumerateFiles(blocksDir, "*.json", SearchOption.AllDirectories))
                {
                    if (Path.GetFileName(file).Equals(RolesFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file), JsonOptions)
                            ?? throw new InvalidDataException($"Roles file without entries: {file}");
                        foreach (var (role, block) in entries) roles[role.Trim()] = block.Trim().ToLowerInvariant();
                        continue;
                    }
                    string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                    blockFiles.Add(($"{namespaceName}:{name}", file));
                }
            }

            string textureDir = Path.Combine(namespaceDir, "Textures");
            if (Directory.Exists(textureDir))
            {
                foreach (string file in Directory.EnumerateFiles(textureDir, "*.png", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                    textures.Add(($"{namespaceName}:{name}", file));
                }
            }
        }

        blockFiles.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        // Block IDs come from this order, so two files with one name (e.g. a stale copy in a subfolder of a build's
        // Content folder) would silently add IDs and make a server and its clients disagree. Refuse them instead.
        for (int i = 1; i < blockFiles.Count; i++)
            if (blockFiles[i].Id == blockFiles[i - 1].Id)
                throw new InvalidDataException(
                    $"Two block files are named '{blockFiles[i].Id}': {blockFiles[i - 1].FullPath} and {blockFiles[i].FullPath}. Delete the stale one.");
        textures.Sort((a, b) => string.CompareOrdinal(a.TextureId, b.TextureId));

        var blocks = new List<(string BlockId, string FullPath, BlockFile Data)>();
        foreach (var (blockId, fullPath) in blockFiles)
        {
            var data = JsonSerializer.Deserialize<BlockFile>(File.ReadAllText(fullPath), JsonOptions);
            if (data?.Textures is null)
                throw new InvalidDataException($"Block file without valid 'textures': {fullPath}");
            blocks.Add((blockId, fullPath, data));
        }
        return (blocks, textures, roles);
    }

    private static BlockRegistry? _defaultRegistry;

    public static BlockRegistry Current =>
        EngineContext.Current?.BlockRegistry ?? (_defaultRegistry ??= CreateDefaultRegistry());

    private static BlockRegistry CreateDefaultRegistry()
    {
        var registry = new BlockRegistry();
        if (System.IO.Directory.Exists("Content"))
        {
            try
            {
                registry.InitializeHeadless("Content");
            }
            catch
            {
                // Keep the fallback available when content is incomplete.
            }
        }
        return registry;
    }

    public const int Top = BlockRegistry.Top;
    
    public const int Bottom = BlockRegistry.Bottom;
    
    public const int Front = BlockRegistry.Front;
    
    public const int Back = BlockRegistry.Back;
    
    public const int Left = BlockRegistry.Left;
    
    public const int Right = BlockRegistry.Right;

    public static ushort Air => 0;

    public static void InitializeHeadless(string contentRoot = "Content")
    {
        Current.InitializeHeadless(contentRoot);
    }

    public static void Reset()
    {
        Current.Reset();
    }

    public static ushort Get(int blockId, int faceIndex)
    {
        return Current.Get(blockId, faceIndex);
    }

    public static ushort GetBlockId(string blockName)
    {
        return Current.GetBlockId(blockName);
    }

    public static bool HasTag(ushort blockId, string tag)
    {
        return Current.HasTag(blockId, tag);
    }

    public static IReadOnlyCollection<ushort> GetByTag(string tag)
    {
        return Current.GetByTag(tag);
    }
}