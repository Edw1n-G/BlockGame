using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Caverns;

/// <summary>What a <see cref="CavernGrowth"/> looks like.</summary>
public enum GrowthKind
{
    /// <summary>A pillar of rock that gets thinner towards its tip: stalagmites and stalactites.</summary>
    Spike,
    /// <summary>A few leaning shards from one root.</summary>
    Crystal,
    /// <summary>A stem with a domed cap.</summary>
    Mushroom
}

/// <summary>Something that stands or hangs in a cavern.</summary>
/// <param name="Block">The spike, the shards, or the mushroom's cap.</param>
/// <param name="Stem">A mushroom's stem.</param>
/// <param name="Chance">Share of the columns it starts from.</param>
/// <param name="MinLength">Height of a small one, up to <paramref name="MaxLength"/>; never more than the room allows.</param>
/// <param name="Ceiling">Whether it may hang from the ceiling, too (mushrooms never do).</param>
/// <param name="Width">How thick a crystal's shards are at the root; they get thinner towards the tip.</param>
public sealed record CavernGrowth(GrowthKind Kind, string Block, string Stem = "", float Chance = 0.01f, int MinLength = 2, int MaxLength = 5, bool Ceiling = false, int Width = 1);

/// <summary>A kind of cavern, as written in its file: <c>Content/&lt;Namespace&gt;/Caverns/*.json</c>.</summary>
/// <param name="Weight">How often it is picked compared to the others of a biome.</param>
/// <param name="MinY">Lowest and highest world height of its middle.</param>
/// <param name="Floor">Block on <paramref name="FloorShare"/> of the floor, in patches; empty for bare rock.</param>
/// <param name="Wall">Block in patches on walls and ceiling; empty for bare rock.</param>
/// <param name="Pool">Fluid in the low parts of the floor; empty for none.</param>
/// <param name="PoolLevel">Its surface compared to the average floor: 0 fills about half of the cavern, -1 and less only hollows.</param>
/// <param name="Light">Block set into the wall of the way down every few steps; empty for none.</param>
/// <param name="Mark">Block of the shards that stand around the mouth of the way; the light when the file names none.</param>
/// <param name="UnderIslands">Whether it is a hall deep under each group of floating islands of a planet, and nowhere else.</param>
public sealed record CavernDefinition(string Name, float Weight, IReadOnlySet<Biome> Biomes, int MinY, int MaxY,
    string Floor, float FloorShare, string Wall, float WallShare, string Pool, int PoolLevel, string Light, string Mark, IReadOnlyList<CavernGrowth> Growths, bool UnderIslands = false)
{
    public const string Folder = "Caverns";
    /// <summary>Longest growth.</summary>
    public const int MaxGrowth = 32;
    /// <summary>Thickest one.</summary>
    public const int MaxWidth = 7;

    /// <summary>All caverns of the content folder, loaded once.</summary>
    public static IReadOnlyList<CavernDefinition> Shipped => ContentFolders.Of().Once(() => Load(ContentFolders.Root));

    private sealed class CavernFile
    {
        public float Weight { get; set; } = 1;
        public string[]? Biomes { get; set; }
        public int MinY { get; set; } = -44;
        public int MaxY { get; set; } = -18;
        public string? Floor { get; set; }
        public float FloorShare { get; set; } = 1;
        public string? Wall { get; set; }
        public float WallShare { get; set; } = 1;
        public string? Pool { get; set; }
        public int PoolLevel { get; set; } = -1;
        public string? Light { get; set; }
        public string? Mark { get; set; }
        public bool UnderIslands { get; set; }
        public CavernGrowth[]? Growths { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Reads every namespace's cavern files; a later namespace replaces one of the same name.</summary>
    public static CavernDefinition[] Load(string contentRoot)
    {
        var byName = new SortedDictionary<string, CavernDefinition>(StringComparer.Ordinal);
        foreach (var file in ContentFolders.Files(Folder, contentRoot))
        {
            string name = file.Name.ToLowerInvariant();
            byName[name] = file.Read(text => Parse(name, text));
        }
        return [.. byName.Values];
    }

    public static CavernDefinition Parse(string name, string json)
    {
        InvalidDataException Bad(string why) => new($"Cavern {name}: {why}");
        var file = JsonSerializer.Deserialize<CavernFile>(json, Options) ?? throw Bad("empty file");
        if (file.MinY > file.MaxY) throw Bad("minY lies above maxY");
        foreach (var growth in file.Growths ?? [])
        {
            if (string.IsNullOrWhiteSpace(growth.Block)) throw Bad("a growth needs a block");
            if (growth.Kind == GrowthKind.Mushroom && string.IsNullOrWhiteSpace(growth.Stem)) throw Bad("a mushroom needs a stem");
            if (growth.MinLength < 1 || growth.MaxLength < growth.MinLength || growth.MaxLength > MaxGrowth)
                throw Bad($"a growth is 1 to {MaxGrowth} blocks long");
        }
        var biomes = (file.Biomes ?? Enum.GetNames<Biome>())
            .Select(b => Enum.TryParse(b, true, out Biome biome) ? biome : throw Bad($"unknown biome {b}")).ToArray();
        return new CavernDefinition(name, Math.Max(0, file.Weight), Generation.Biomes.Named(biomes), file.MinY, file.MaxY,
            Clean(file.Floor), Math.Clamp(file.FloorShare, 0, 1), Clean(file.Wall), Math.Clamp(file.WallShare, 0, 1), Clean(file.Pool), Math.Clamp(file.PoolLevel, -4, 0), Clean(file.Light), Clean(file.Mark ?? file.Light),
            [.. (file.Growths ?? []).Select(g => g with { Block = Clean(g.Block), Stem = Clean(g.Stem), Chance = Math.Clamp(g.Chance, 0, 1), Width = Math.Clamp(g.Width, 1, MaxWidth) })], file.UnderIslands);
    }

    private static string Clean(string? block) => (block ?? "").Trim().ToLowerInvariant();

    /// <summary>Everything that decides what is generated, for comparing the content of a server and its clients.</summary>
    public void AppendCanonicalText(StringBuilder text)
    {
        text.Append(CultureInfo.InvariantCulture, $"{Name} {Weight:R} ").AppendJoin(',', Biomes.Order())
            .Append(CultureInfo.InvariantCulture, $" {MinY} {MaxY} {Floor} {FloorShare:R} {Wall} {WallShare:R} {Pool} {PoolLevel} {Light} {Mark} {UnderIslands}");
        foreach (var g in Growths)
            text.Append(CultureInfo.InvariantCulture, $" {g.Kind} {g.Block} {g.Stem} {g.Chance:R} {g.MinLength} {g.MaxLength} {g.Ceiling} {g.Width}");
        text.Append('\n');
    }
}

/// <summary>A <see cref="CavernDefinition"/> with block IDs; 0 where it names no block.</summary>
public sealed record Cavern(CavernDefinition Definition, ushort Floor, ushort Wall, ushort Pool, ushort Light, ushort Mark, IReadOnlyList<(CavernGrowth Growth, ushort Block, ushort Stem)> Growths)
{
    /// <summary>The caverns whose blocks all exist; others are left out, like recipes. They do without blocks that a mod removed.</summary>
    public static IReadOnlyList<Cavern> Resolve(IEnumerable<CavernDefinition> definitions, BlockRegistry registry)
    {
        var result = new List<Cavern>();
        foreach (var d in definitions)
        {
            bool known = true;
            ushort Id(string name)
            {
                if (name == "") return 0;
                if (registry.TryGetBlockId(name, out ushort id)) return id;
                known &= registry.IsRemoved(name);
                return 0;
            }
            var cavern = new Cavern(d, Id(d.Floor), Id(d.Wall), Id(d.Pool), Id(d.Light), Id(d.Mark), [.. d.Growths.Where(g => !registry.IsRemoved(g.Block) && !registry.IsRemoved(g.Stem)).Select(g => (g, Id(g.Block), Id(g.Stem)))]);
            if (known) result.Add(cavern);
        }
        return result;
    }
}
