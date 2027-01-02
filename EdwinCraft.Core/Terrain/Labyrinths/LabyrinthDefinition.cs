using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Terrain.Labyrinths;

/// <summary>Where on a planet a kind of labyrinth lies.</summary>
public enum LabyrinthPlace
{
    /// <summary>In the land around the start, inside the first rim.</summary>
    StartLand,
    /// <summary>Between the two rims.</summary>
    MiddleLands,
    /// <summary>In the dark lands behind the second rim.</summary>
    FarLands,
    /// <summary>Below the first rim, with a mouth on each side of it.</summary>
    StartRim,
    /// <summary>Below the second rim, with a mouth on each side of it.</summary>
    FarRim,
    /// <summary>From the middle lands down to the shore of the boss sea.</summary>
    SeaShore,
    /// <summary>From the far lands down to the ground of the deep world.</summary>
    DeepWorld
}

/// <summary>A kind of labyrinth, as written in its file: <c>Content/&lt;Namespace&gt;/Labyrinths/*.json</c>.</summary>
/// <param name="Count">How many of them a planet has, as far as it has places for them.</param>
/// <param name="Columns">Rooms side by side; <paramref name="Rows"/> lead away from the entrance, or through below a rim.</param>
/// <param name="Top">Height of the floor of the uppermost level; null for <paramref name="Depth"/> blocks below the lowest ground above it. Without meaning where it leads down to a place of its own.</param>
/// <param name="Shell">Block of the rock around rooms and corridors; empty for the rock that is there.</param>
/// <param name="Floor">Block on <paramref name="FloorShare"/> of the floor, in patches, and <paramref name="Wall"/> the same on the walls.</param>
/// <param name="Light">Block in the walls of <paramref name="Lights"/> of the rooms, and here and there on the way down.</param>
/// <param name="Mark">Block of the standing stones around a mouth, which carry the light.</param>
/// <param name="Chests">Share of the dead ends with a chest. A labyrinth with one mouth always has one at its end.</param>
public sealed record LabyrinthDefinition(string Name, LabyrinthPlace Place, int Count, int Columns, int Rows, int Levels, int? Top, int Depth,
    float Climbs, float Loops, float Drops, string Shell, string Floor, float FloorShare, string Wall, float WallShare, string Light, float Lights, string Mark,
    float Chests, IReadOnlyList<CavernGrowth> Growths, IReadOnlyList<LootEntry> Loot)
{
    public const string Folder = "Labyrinths";
    /// <summary>Most rooms in a direction.</summary>
    public const int MostRooms = 9, MostLevels = 48;

    /// <summary>Whether it leads below a rim from one side to the other.</summary>
    public bool IsShortcut => Place is LabyrinthPlace.StartRim or LabyrinthPlace.FarRim;

    /// <summary>Whether it leads from the surface down to a place far below, which decides its depth.</summary>
    public bool IsDescent => Place is LabyrinthPlace.SeaShore or LabyrinthPlace.DeepWorld;
    /// <summary>Whether it has an end to come out at, and so no treasure there.</summary>
    public bool HasTwoEnds => IsShortcut || IsDescent;

    /// <summary>All labyrinths of the content folder, loaded once.</summary>
    public static IReadOnlyList<LabyrinthDefinition> Shipped => ContentFolders.Of().Once(() => Load(ContentFolders.Root));

    private sealed class LabyrinthFile
    {
        public LabyrinthPlace Place { get; set; }
        public int Count { get; set; } = 1;
        public int Columns { get; set; } = 3;
        public int Rows { get; set; } = 3;
        public int Levels { get; set; } = 1;
        public int? Top { get; set; }
        public int Depth { get; set; } = 30;
        public float Climbs { get; set; } = 1;
        public float Loops { get; set; } = 0.1f;
        public float Drops { get; set; }
        public string? Shell { get; set; }
        public string? Floor { get; set; }
        public float FloorShare { get; set; } = 1;
        public string? Wall { get; set; }
        public float WallShare { get; set; } = 1;
        public string? Light { get; set; }
        public float Lights { get; set; } = 0.3f;
        public string? Mark { get; set; }
        public float Chests { get; set; }
        public CavernGrowth[]? Growths { get; set; }
        public LootEntry[]? Loot { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Reads every namespace's files; a later namespace replaces one of the same name.</summary>
    public static LabyrinthDefinition[] Load(string contentRoot)
    {
        var byName = new SortedDictionary<string, LabyrinthDefinition>(StringComparer.Ordinal);
        foreach (var file in ContentFolders.Files(Folder, contentRoot))
        {
            string name = file.Name.ToLowerInvariant();
            byName[name] = file.Read(text => Parse(name, text));
        }
        return [.. byName.Values];
    }

    public static LabyrinthDefinition Parse(string name, string json)
    {
        InvalidDataException Bad(string why) => new($"Labyrinth {name}: {why}");
        var f = JsonSerializer.Deserialize<LabyrinthFile>(json, Options) ?? throw Bad("empty file");
        foreach (int rooms in new[] { f.Columns, f.Rows })
            if (rooms is < 1 or > MostRooms) throw Bad($"it has 1 to {MostRooms} columns and rows");
        if (f.Levels is < 1 or > MostLevels) throw Bad($"it has 1 to {MostLevels} levels");
        if (f.Columns * f.Rows * f.Levels < 2) throw Bad("it needs more than one room");
        if (f.Count is < 0 or > 100) throw Bad("count is 0 to 100");
        foreach (var growth in f.Growths ?? [])
        {
            if (string.IsNullOrWhiteSpace(growth.Block)) throw Bad("a growth needs a block");
            if (growth.Kind != GrowthKind.Spike) throw Bad("only spikes grow in a labyrinth");
            if (growth.MinLength < 1 || growth.MaxLength < growth.MinLength || growth.MaxLength > CavernDefinition.MaxGrowth) throw Bad($"a growth is 1 to {CavernDefinition.MaxGrowth} blocks long");
        }
        if (f.Loot?.Any(l => string.IsNullOrWhiteSpace(l?.Block) || l.Count is < 1 or > Player.Inventory.MaxCount) == true) throw Bad($"loot needs a block and a count of 1 to {Player.Inventory.MaxCount}");
        return new LabyrinthDefinition(name, f.Place, f.Count, f.Columns, f.Rows, f.Levels, f.Top, Math.Max(0, f.Depth),
            Math.Max(0, f.Climbs), Share(f.Loops), Share(f.Drops), Clean(f.Shell), Clean(f.Floor), Share(f.FloorShare), Clean(f.Wall), Share(f.WallShare), Clean(f.Light), Share(f.Lights), Clean(f.Mark),
            Share(f.Chests), [.. (f.Growths ?? []).Select(g => g with { Block = Clean(g.Block), Stem = "", Chance = Share(g.Chance) })],
            [.. (f.Loot ?? []).Select(l => l with { Block = Clean(l.Block) })]);
    }

    private static float Share(float value) => Math.Clamp(value, 0, 1);
    private static string Clean(string? block) => (block ?? "").Trim().ToLowerInvariant();

    /// <summary>Everything that decides what is generated, for comparing the content of a server and its clients.</summary>
    public void AppendCanonicalText(StringBuilder text)
    {
        text.Append(CultureInfo.InvariantCulture, $"{Name} {Place} {Count} {Columns} {Rows} {Levels} {Top} {Depth} {Climbs:R} {Loops:R} {Drops:R} {Shell} {Floor} {FloorShare:R} {Wall} {WallShare:R} {Light} {Lights:R} {Mark} {Chests:R}");
        foreach (var g in Growths) text.Append(CultureInfo.InvariantCulture, $" {g.Kind} {g.Block} {g.Chance:R} {g.MinLength} {g.MaxLength} {g.Ceiling}");
        text.Append('\n');
    }
}

/// <summary>A <see cref="LabyrinthDefinition"/> with block IDs; 0 where it names no block.</summary>
/// <param name="Loot">The definition's loot without blocks that do not exist.</param>
public sealed record Labyrinth(LabyrinthDefinition Definition, ushort Shell, ushort Floor, ushort Wall, ushort Light, ushort Mark,
    IReadOnlyList<(CavernGrowth Growth, ushort Block)> Growths, IReadOnlyList<(ushort Block, int Count, float Chance)> Loot)
{
    /// <summary>The labyrinths whose blocks all exist; others are left out, like caverns. They do without blocks that a mod removed.</summary>
    public static IReadOnlyList<Labyrinth> Resolve(IEnumerable<LabyrinthDefinition> definitions, BlockRegistry registry)
    {
        var result = new List<Labyrinth>();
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
            var labyrinth = new Labyrinth(d, Id(d.Shell), Id(d.Floor), Id(d.Wall), Id(d.Light), Id(d.Mark),
                [.. d.Growths.Where(g => !registry.IsRemoved(g.Block)).Select(g => (g, Id(g.Block)))],
                [.. d.Loot.Where(l => registry.TryGetBlockId(l.Block, out _)).Select(l => (registry.GetBlockId(l.Block), l.Count, l.Chance))]);
            if (known) result.Add(labyrinth);
        }
        return result;
    }
}
