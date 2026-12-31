using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using System.Text.Json;

namespace EdwinCraft.Core.Blocks;

/// <summary>Reads block files for a <see cref="BlockRegistry"/> and names the faces of a block.</summary>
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

    internal sealed class ModelFile
    {
        public string? Mesh { get; set; }
        public bool Turns { get; set; }
        public float Sways { get; set; }
        /// <summary>A color ("#C39D49") the ground below takes on some way off, where thin plants would hardly show, and how much of it, 0 to 1.</summary>
        public string? Ground { get; set; }
        public float Cover { get; set; }
        /// <summary>Models for the block on a wall (which is at -Z in the file) and under the ceiling (see <see cref="Mount"/>).</summary>
        public string? Wall { get; set; }
        public string? Ceiling { get; set; }
        /// <summary>Textures of the models that shine by themselves, as brightly as the block's light. The block's scroll and wobble move them.</summary>
        public List<string>? Shines { get; set; }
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
        /// <summary>The cells it takes in the backpack and how many make a stack (see <see cref="ItemShape"/>).</summary>
        public ItemFile? Item { get; set; }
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
        /// <summary>
        /// Shows the block as a 3D model from the Models folder instead of a cube (see <see cref="Models.BlockModel"/>). Its textures are
        /// then what far terrain, particles and maps show. The model's size also says where one can aim at the block and, if it is solid, stand.
        /// </summary>
        public ModelFile? Model { get; set; }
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
        public GiftFile? Gift { get; set; }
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
        public float[]? Blades { get; set; }
        /// <summary>How those blades look, see <see cref="Blocks.BladeStyle"/>.</summary>
        public BladeStyleFile? BladeStyle { get; set; }
        /// <summary>Texture scroll in texture widths per second, [u, v] (flowing water, lava); none when absent.</summary>
        public float[]? Scroll { get; set; }
        /// <summary>How far, in texture widths, the terrain shader sways the block's texels over time (ripples); 0 for none.</summary>
        public float Wobble { get; set; }
    }

    internal sealed class BladeStyleFile
    {
        public float? Lean { get; set; }
        public float? Width { get; set; }
        public float? Clumps { get; set; }
        public float[]? Tip { get; set; }
        public float? Plumes { get; set; }
        public float[]? PlumeColor { get; set; }
        public float? Flowers { get; set; }
        public float[][]? FlowerColors { get; set; }
    }

    internal sealed class ItemFile
    {
        public int? Width { get; set; }
        public int? Height { get; set; }
        public int? Stack { get; set; }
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

    /// <param name="IsRemoved">Whether a mod took a block away, so that others naming it are no mistake.</param>
    internal sealed record LoadedBlocks(List<(string BlockId, string FullPath, BlockFile Data)> Blocks, List<(string TextureId, string FullPath)> Textures, TextureMaps[] Maps,
        Dictionary<string, string> Roles, Dictionary<string, ContentFile> Models, Func<string, bool> IsRemoved);

    internal static LoadedBlocks Load(string root)
    {
        var content = ContentFolders.Of(root);
        var blockFiles = new List<(string Id, ContentFile File)>();
        var roles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // In loading order, so a later mod's roles.json can reassign a role.
        foreach (var file in content.Files("Blocks"))
        {
            if (Path.GetFileName(file.Relative).Equals(RolesFileName, StringComparison.OrdinalIgnoreCase))
            {
                var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(file.ReadText(), JsonOptions)
                    ?? throw new InvalidDataException($"Roles file without entries: {file.Path}");
                foreach (var (role, block) in entries) roles[role.Trim()] = block.Trim().ToLowerInvariant();
            }
            else blockFiles.Add(($"{file.Namespace}:{file.Name.ToLowerInvariant()}", file));
        }
        var pictures = content.Files("Textures", ".png").Select(file => (TextureId: $"{file.Namespace}:{file.Name.ToLowerInvariant()}", File: file)).ToList();

        blockFiles.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        // Block IDs come from this order, so two files with one name (e.g. a stale copy in a subfolder of a build's
        // Content folder) would silently add IDs and make a server and its clients disagree. Refuse them instead.
        for (int i = 1; i < blockFiles.Count; i++)
            if (blockFiles[i].Id == blockFiles[i - 1].Id)
                throw new InvalidDataException(
                    $"Two block files are named '{blockFiles[i].Id}': {blockFiles[i - 1].File.Path} and {blockFiles[i].File.Path}. Delete the stale one.");
        pictures.Sort((a, b) => string.CompareOrdinal(a.TextureId, b.TextureId));
        var textures = pictures.Select(picture => (picture.TextureId, FullPath: picture.File.Path)).ToList();

        var blocks = new List<(string BlockId, string FullPath, BlockFile Data)>();
        foreach (var (blockId, file) in blockFiles)
        {
            string fullPath = file.Path;
            BlockFile? data;
            try { data = JsonSerializer.Deserialize<BlockFile>(file.ReadText(), JsonOptions); }
            catch (JsonException e) { throw new InvalidDataException($"{fullPath}: {e.Message}", e); }
            if (data?.Textures is null)
                throw new InvalidDataException($"Block file without valid 'textures': {fullPath}");
            blocks.Add((blockId, fullPath, data));
        }
        var models = new Dictionary<string, ContentFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in content.Files("Models", ".glb")) models[$"{file.Namespace}:{file.Name}"] = file;
        return new LoadedBlocks(blocks, textures, TextureMaps.Find(content, pictures), roles, models, content.IsRemovedBlock);
    }

    public const int Top = BlockRegistry.Top;
    
    public const int Bottom = BlockRegistry.Bottom;
    
    public const int Front = BlockRegistry.Front;
    
    public const int Back = BlockRegistry.Back;
    
    public const int Left = BlockRegistry.Left;
    
    public const int Right = BlockRegistry.Right;
}
