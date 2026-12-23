using System.Globalization;
using System.Text;
using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>What the ground of a biome is made of, as written in <c>Content/&lt;Namespace&gt;/Biomes/&lt;biome&gt;.json</c>.</summary>
/// <param name="Top">Block on open ground above the beach and below the snow line; grass when empty.</param>
/// <param name="Patch">Block on <paramref name="PatchShare"/> of the open ground instead, in patches; none when empty.</param>
/// <param name="Under">The few blocks below the top; dirt when empty.</param>
/// <param name="Layers">Rock in level layers from sea level up, repeated from the start after the last; stone when empty.</param>
public sealed record BiomeSurfaceDefinition(Biome Biome, string Top, string Patch, float PatchShare, string Under, IReadOnlyList<(string Block, int Height)> Layers)
{
    public const string Folder = "Biomes";

    private static BiomeSurfaceDefinition[]? _shipped;
    /// <summary>All biome files of the content folder, loaded once.</summary>
    public static IReadOnlyList<BiomeSurfaceDefinition> Shipped => _shipped ??= Load(ContentFolders.Root);

    private sealed record LayerEntry(string? Block, int Height = 1);

    private sealed class SurfaceFile
    {
        public string? Top { get; set; }
        public string? Patch { get; set; }
        public float PatchShare { get; set; } = 0.5f;
        public string? Under { get; set; }
        public LayerEntry[]? Layers { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Reads every namespace's biome files; a later namespace replaces one of the same name.</summary>
    public static BiomeSurfaceDefinition[] Load(string contentRoot)
    {
        var byBiome = new SortedDictionary<Biome, BiomeSurfaceDefinition>();
        foreach (string folder in ContentFolders.Folders(Folder, contentRoot))
            foreach (string file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories))
            {
                var surface = Parse(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file));
                byBiome[surface.Biome] = surface;
            }
        return [.. byBiome.Values];
    }

    public static BiomeSurfaceDefinition Parse(string name, string json)
    {
        InvalidDataException Bad(string why) => new($"Biome {name}: {why}");
        // The first five follow from the block roles, and the blocks of old worlds with them.
        if (!Enum.TryParse(name, true, out Biome biome) || Biomes.Family(biome) == biome)
            throw Bad($"only {string.Join(", ", Enum.GetValues<Biome>().Where(b => Biomes.Family(b) != b))} have a file");
        var file = JsonSerializer.Deserialize<SurfaceFile>(json, Options) ?? throw Bad("empty file");
        if (file.Layers?.Any(l => string.IsNullOrWhiteSpace(l?.Block) || l.Height is < 1 or > 64) == true) throw Bad("a layer needs a block and a height of 1 to 64");
        return new BiomeSurfaceDefinition(biome, Clean(file.Top), Clean(file.Patch), Math.Clamp(file.PatchShare, 0, 1), Clean(file.Under),
            [.. (file.Layers ?? []).Select(l => (Clean(l.Block), l.Height))]);
    }

    private static string Clean(string? block) => (block ?? "").Trim().ToLowerInvariant();

    /// <summary>Everything that decides what is generated, for comparing the content of a server and its clients.</summary>
    public void AppendCanonicalText(StringBuilder text) =>
        text.Append(CultureInfo.InvariantCulture, $"{Biome} {Top} {Patch} {PatchShare:R} {Under} ")
            .AppendJoin(',', Layers.Select(l => $"{l.Block}*{l.Height}")).Append('\n');
}

/// <summary>A <see cref="BiomeSurfaceDefinition"/> with block IDs.</summary>
/// <param name="Layers">One block per height, from sea level up.</param>
public sealed record BiomeSurface(ushort Top, ushort Patch, float PatchShare, ushort Under, ushort[] Layers)
{
    // Blocks per cell of the noise that places the patches.
    private const float PatchScale = 7;

    /// <summary>The block on open ground.</summary>
    public ushort TopAt(int seed, int x, int z)
    {
        if (Patch == 0) return Top;
        // The mean of two octaves lies between about 0.15 and 0.85, so the share is stretched to that.
        float noise = (CaveCarver.ValueNoise(seed ^ 0x6A09, x / PatchScale, 0, z / PatchScale) * 2
            + CaveCarver.ValueNoise(seed ^ 0x3C6E, x / PatchScale * 2.7f, 0, z / PatchScale * 2.7f)) / 3;
        return noise < 0.15f + 0.7f * PatchShare ? Patch : Top;
    }

    /// <summary>The rock at a height; null where it is ordinary stone.</summary>
    public ushort? RockAt(int y) => Layers.Length == 0 || y < TerrainGenerator.SeaLevel ? null : Layers[(y - TerrainGenerator.SeaLevel) % Layers.Length];

    /// <summary>By biome; null for biomes without a file, and for those whose file names a block that does not exist.</summary>
    public static BiomeSurface?[] Resolve(IEnumerable<BiomeSurfaceDefinition> definitions, BlockRegistry registry)
    {
        var result = new BiomeSurface?[Enum.GetValues<Biome>().Length];
        foreach (var d in definitions)
        {
            bool known = true;
            ushort Id(string name, string? role = null)
            {
                if (name == "") return role is null ? (ushort)0 : registry.GetRoleBlock(role);
                if (registry.TryGetBlockId(name, out ushort id)) return id;
                known = false;
                return 0;
            }
            var layers = d.Layers.SelectMany(l => Enumerable.Repeat(Id(l.Block), l.Height)).ToArray();
            var surface = new BiomeSurface(Id(d.Top, BlockRoles.Grass), Id(d.Patch), d.PatchShare, Id(d.Under, BlockRoles.Dirt), layers);
            if (known) result[(int)d.Biome] = surface;
        }
        return result;
    }
}
