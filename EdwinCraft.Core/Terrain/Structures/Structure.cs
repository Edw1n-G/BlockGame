using System.Text;
using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>Something a chest in a building may hold: with this chance, 1 to <paramref name="Count"/> of a block.</summary>
public sealed record LootEntry(string Block, int Count = 1, float Chance = 1);

/// <summary>A building the world generator can put up, as written in its file: blocks by name.</summary>
/// <param name="Weight">How often it is picked compared to the others of a biome.</param>
/// <param name="Decay">0 for an intact building; up to this share of a wall's height is missing in a ruin.</param>
/// <param name="Foundation">Block that fills the gap below the floor on uneven ground.</param>
/// <param name="Inhabited">Whether someone lives in it: needs a door in the middle of the front and room behind it.</param>
/// <param name="Square">Whether it stands in the middle of a village, in every biome.</param>
/// <param name="Garden">Whether it is a field that villages of its biomes lay out beside the houses.</param>
/// <param name="Loot">What its chests may hold when they are found; a server decides that alone.</param>
/// <param name="Landmark">A place to discover rather than a house: only in worlds with <see cref="Settings.IWorldSettings.Landmarks"/>, where no house stands.</param>
/// <param name="Sunk">How many of the lowest layers lie below the ground, for rooms under the earth.</param>
/// <param name="Slope">How many blocks more than usual the ground below may rise or fall; large ones find no place without it.</param>
/// <param name="Outpost">Whether it stands only at the outposts of a planet, high in the mountains.</param>
/// <param name="Grown">Whether only the people of a settlement put it up while the world runs; the generator never does.</param>
/// <param name="City">What it is for in a city, one of <see cref="CityUse"/> or a use of a mod; null for a building that stands elsewhere. Nothing but a city gets it.</param>
/// <param name="Cells">Block names in order x, y, z; "" is air and null leaves the terrain as it is.</param>
public sealed record StructureDefinition(string Name, float Weight, float Decay, IReadOnlySet<Biome> Biomes, string Foundation,
    int SizeX, int SizeY, int SizeZ, string?[] Cells, bool Inhabited = false, bool Square = false, IReadOnlyList<LootEntry>? Loot = null,
    bool Garden = false, bool Landmark = false, int Sunk = 0, int Slope = 0, bool Outpost = false, bool Grown = false, string? City = null)
{
    /// <summary>Structure files: <c>Content/&lt;Namespace&gt;/Structures/*.json</c>, one building each.</summary>
    public const string Folder = "Structures";
    /// <summary>Largest width and depth, so a building fits between the borders of its region.</summary>
    public const int MaxWidth = 32;
    public const int MaxHeight = 32;
    public const int MaxSlope = 8;

    /// <summary>All structures of the content folder, loaded once.</summary>
    public static IReadOnlyList<StructureDefinition> Shipped => ContentFolders.Of().Once(() => Load(ContentFolders.Root));

    private sealed class StructureFile
    {
        public float Weight { get; set; } = 1;
        public float Decay { get; set; }
        public bool Inhabited { get; set; }
        public bool Square { get; set; }
        public bool Garden { get; set; }
        public bool Landmark { get; set; }
        public bool Outpost { get; set; }
        public bool Grown { get; set; }
        public int Sunk { get; set; }
        public int Slope { get; set; }
        public string? City { get; set; }
        public string[]? Biomes { get; set; }
        public string? Foundation { get; set; }
        public Dictionary<string, string>? Blocks { get; set; }
        public Dictionary<string, Variant>? Variants { get; set; }
        public LootEntry[]? Loot { get; set; }
        public string[][]? Layers { get; set; }
    }

    /// <summary>The same building for other biomes, with some of its blocks changed.</summary>
    private sealed class Variant
    {
        public string[]? Biomes { get; set; }
        public string? Foundation { get; set; }
        public Dictionary<string, string>? Blocks { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Reads every namespace's structure files; a later namespace replaces one of the same name.</summary>
    public static StructureDefinition[] Load(string contentRoot)
    {
        var byName = new SortedDictionary<string, StructureDefinition>(StringComparer.Ordinal);
        foreach (var file in ContentFolders.Files(Folder, contentRoot))
        {
            string name = file.Name.ToLowerInvariant();
            // A file that replaces another one takes its variants away, too.
            foreach (string old in byName.Keys.Where(k => k.StartsWith(name + VariantMark, StringComparison.Ordinal)).ToArray()) byName.Remove(old);
            foreach (var definition in file.Read(text => ParseAll(name, text))) byName[definition.Name] = definition;
        }
        return [.. byName.Values];
    }

    private const char VariantMark = '@';

    /// <summary>The building of a file and its <c>variants</c>, which are named after it: <c>inn@cold</c>.</summary>
    public static StructureDefinition[] ParseAll(string name, string json)
    {
        var file = JsonSerializer.Deserialize<StructureFile>(json, Options) ?? throw new InvalidDataException($"Structure {name}: empty file");
        var all = new List<StructureDefinition> { Build(name, file) };
        var blocks = file.Blocks;
        string? foundation = file.Foundation;
        foreach (var (key, variant) in file.Variants ?? [])
        {
            if (variant?.Biomes is not { Length: > 0 }) throw new InvalidDataException($"Structure {name}: variant {key} needs biomes");
            file.Biomes = variant.Biomes;
            file.Foundation = variant.Foundation ?? foundation;
            file.Blocks = new Dictionary<string, string>(blocks ?? []);
            foreach (var (letter, block) in variant.Blocks ?? []) file.Blocks[letter] = block;
            all.Add(Build(name + VariantMark + key.ToLowerInvariant(), file));
        }
        // A biome takes the variant made for it, not the building its family has.
        if (all.Count > 1) all[0] = all[0] with { Biomes = all[0].Biomes.Except(all.Skip(1).SelectMany(v => v.Biomes)).ToHashSet() };
        return [.. all];
    }

    /// <summary>
    /// Reads one file, without its variants. <c>layers</c> go from the floor up; each is a list of rows (z) of characters (x) that <c>blocks</c>
    /// names. A dot is air and a space leaves the terrain alone.
    /// </summary>
    public static StructureDefinition Parse(string name, string json) => ParseAll(name, json)[0];

    private static StructureDefinition Build(string name, StructureFile file)
    {
        InvalidDataException Bad(string why) => new($"Structure {name}: {why}");
        if (file.Layers is not { Length: > 0 and <= MaxHeight } layers || layers[0] is not { Length: > 0 and <= MaxWidth } first
            || first[0].Length is 0 or > MaxWidth)
            throw Bad($"needs layers of at most {MaxWidth}x{MaxWidth} blocks, at most {MaxHeight} of them");
        if (string.IsNullOrWhiteSpace(file.Foundation)) throw Bad("needs a foundation block");
        int sizeX = first[0].Length, sizeY = layers.Length, sizeZ = first.Length;
        var cells = new string?[sizeX * sizeY * sizeZ];
        for (int y = 0; y < sizeY; y++)
        {
            if (layers[y].Length != sizeZ || layers[y].Any(row => row.Length != sizeX)) throw Bad($"layer {y} is not {sizeX}x{sizeZ}");
            for (int z = 0; z < sizeZ; z++)
            for (int x = 0; x < sizeX; x++)
            {
                char c = layers[y][z][x];
                cells[(x * sizeY + y) * sizeZ + z] = c switch
                {
                    ' ' => null,
                    '.' => "",
                    _ => file.Blocks?.GetValueOrDefault(c.ToString())?.Trim().ToLowerInvariant() ?? throw Bad($"'{c}' is not in blocks")
                };
            }
        }
        if (file.Loot?.Any(l => string.IsNullOrWhiteSpace(l?.Block) || l.Count is < 1 or > Player.Inventory.MaxCount) == true) throw Bad($"loot needs a block and a count of 1 to {Player.Inventory.MaxCount}");
        if (file.Sunk < 0 || file.Sunk >= sizeY) throw Bad("sunk must leave a layer above the ground");
        // Residents and villages reckon with a floor on the ground, and a ruin loses what stands on missing blocks.
        if (file.Sunk > 0 && (!file.Landmark && file.City is null || file.Decay > 0)) throw Bad("only an intact landmark or a building of a city can be sunk");
        if (file.Slope is < 0 or > MaxSlope) throw Bad($"slope must be 0 to {MaxSlope}");
        if (file.Landmark && (file.Inhabited || file.Square)) throw Bad("a landmark has no resident and no village");
        if (file.Outpost && (file.Landmark || file.Square || file.Garden)) throw Bad("an outpost is no landmark, square or garden");
        if (file.Grown && (file.Landmark || file.Square || file.Garden || file.Outpost || file.Inhabited || file.Sunk > 0)) throw Bad("what settlements build themselves can be nothing else");
        if (file.City is not null && (file.Landmark || file.Outpost || file.Garden || file.Decay > 0)) throw Bad("a building of a city is no landmark, outpost, garden or ruin");
        var biomes = (file.Biomes ?? Enum.GetNames<Biome>())
            .Select(b => Enum.TryParse(b, true, out Biome biome) ? biome : throw Bad($"unknown biome {b}")).ToArray();
        return new StructureDefinition(name, Math.Max(0, file.Weight), Math.Clamp(file.Decay, 0, 1), Generation.Biomes.Named(biomes),
            file.Foundation.Trim().ToLowerInvariant(), sizeX, sizeY, sizeZ, cells, file.Inhabited, file.Square,
            [.. (file.Loot ?? []).Select(l => l with { Block = l.Block.Trim().ToLowerInvariant() })], file.Garden, file.Landmark, file.Sunk, file.Slope, file.Outpost, file.Grown, file.City?.Trim().ToLowerInvariant());
    }

    /// <summary>Everything that decides what is built, for comparing the content of a server and its clients.</summary>
    public void AppendCanonicalText(StringBuilder text)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        text.Append(Name).Append(' ').Append(Weight.ToString("R", invariant)).Append(' ').Append(Decay.ToString("R", invariant))
            .Append(' ').AppendJoin(',', Biomes.Order()).Append(' ').Append(Foundation)
            .Append(' ').Append(Inhabited).Append(' ').Append(Square).Append(' ').Append(Garden).Append(' ').Append(Landmark).Append(' ').Append(Outpost).Append(' ').Append(Grown).Append(' ').Append(City ?? "-").Append(' ').Append(Sunk).Append(' ').Append(Slope).Append(' ').Append(SizeX).Append('x').Append(SizeY).Append('x').Append(SizeZ).Append(' ')
            .AppendJoin(',', Cells.Select(c => c ?? "-")).Append('\n');
    }
}

/// <summary>A <see cref="StructureDefinition"/> with block IDs.</summary>
/// <param name="Cells">In order x, y, z; -1 leaves the terrain as it is.</param>
/// <param name="Loot">The definition's loot, without blocks that do not exist.</param>
/// <param name="Turned">The same cells for a building turned by 0 to 3 quarters: stairs turn with it.</param>
public sealed record Structure(StructureDefinition Definition, ushort Foundation, int[] Cells, int[][] Turned, IReadOnlyList<(ushort Block, int Count, float Chance)> Loot)
{
    /// <summary>The block at a place counted as in the file, as it stands in a building with these quarter turns.</summary>
    public int At(int x, int y, int z, int turns) => Turned[turns][(x * Definition.SizeY + y) * Definition.SizeZ + z];

    /// <summary>
    /// A piece of a pattern that goes on along its x axis, such as a wall: <paramref name="length"/> blocks of it from
    /// <paramref name="start"/> on.
    /// </summary>
    public Structure Repeated(int start, int length)
    {
        int slice = Definition.SizeY * Definition.SizeZ, period = Definition.SizeX;
        T[] Take<T>(T[] cells)
        {
            var taken = new T[length * slice];
            for (int x = 0; x < length; x++) Array.Copy(cells, (start + x) % period * slice, taken, x * slice, slice);
            return taken;
        }
        return this with
        {
            Definition = Definition with { SizeX = length, Cells = Take(Definition.Cells) },
            Cells = Take(Cells),
            Turned = Array.ConvertAll(Turned, Take)
        };
    }

    /// <summary>The structures whose blocks all exist; others are left out, like recipes. Where a mod removed a block there is air, or a mod without lanterns would be one without houses.</summary>
    public static IReadOnlyList<Structure> Resolve(IEnumerable<StructureDefinition> definitions, BlockRegistry registry)
    {
        var result = new List<Structure>();
        foreach (var definition in definitions)
        {
            if (!registry.TryGetBlockId(definition.Foundation, out ushort foundation)) continue;
            var ids = definition.Cells.Select(name => name is null ? -1 : name == "" ? 0
                : registry.TryGetBlockId(name, out ushort id) ? id : registry.IsRemoved(name) ? 0 : -2).ToArray();
            if (ids.Contains(-2)) continue;
            FixMounts(ids, definition, registry);
            var turned = new int[4][];
            for (int turns = 0; turns < 4; turns++)
                turned[turns] = Array.ConvertAll(ids, id => id > 0 && registry.StairsOf((ushort)id) is { } stairs ? stairs.Turned((ushort)id, turns)
                    : id > 0 && registry.MountOf((ushort)id) is { } mount ? mount.Turned((ushort)id, turns) : id);
            var loot = (definition.Loot ?? []).Where(l => registry.TryGetBlockId(l.Block, out _)).Select(l => (registry.GetBlockId(l.Block), l.Count, l.Chance)).ToArray();
            result.Add(new Structure(definition, foundation, ids, turned, loot));
        }
        return result;
    }

    // A building's file only says that there is a lantern: with nothing below it hangs from the ceiling or on a wall.
    private static void FixMounts(int[] ids, StructureDefinition definition, BlockRegistry registry)
    {
        var (sizeX, sizeY, sizeZ) = (definition.SizeX, definition.SizeY, definition.SizeZ);
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i] <= 0 || registry.MountOf((ushort)ids[i]) is not { } mount || ids[i] != mount.Standing) continue;
            int x = i / sizeZ / sizeY, y = i / sizeZ % sizeY, z = i % sizeZ;
            ushort best = mount.Best((dx, dy, dz) =>
            {
                int nx = x + dx, ny = y + dy, nz = z + dz;
                // The lowest layer stands on the ground.
                if (ny < 0) return true;
                return nx >= 0 && nx < sizeX && ny < sizeY && nz >= 0 && nz < sizeZ && ids[(nx * sizeY + ny) * sizeZ + nz] is > 0 and var beside
                    && registry.Holds((ushort)beside, -dx, -dy, -dz);
            });
            if (best != 0) ids[i] = best;
        }
    }
}
