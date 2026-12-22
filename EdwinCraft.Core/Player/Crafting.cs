namespace EdwinCraft.Core.Player;

/// <summary>
/// A crafting recipe resolved to block IDs: uses up <see cref="Inputs"/> and adds <see cref="Count"/> of <see cref="Output"/>.
/// It needs the block <see cref="Station"/> nearby, unless that is 0.
/// </summary>
public sealed record Recipe(ushort Output, int Count, IReadOnlyList<(ushort Block, int Count)> Inputs, ushort Station = 0);

/// <summary>A recipe as its file has it, with block names; <see cref="Station"/> is null for one that needs only hands.</summary>
public sealed record RecipeDefinition(string Output, int Count, (string Block, int Count)[] Inputs, string? Station = null);

/// <summary>
/// Turns carried blocks into other blocks (walking/survival only; flying has every block anyway).
/// Recipes are written with block names, so a recipe whose blocks are missing from the content is simply left out.
/// </summary>
public static class Crafting
{
    /// <summary>Recipe files: <c>Content/&lt;Namespace&gt;/Recipes/*.json</c>, each a list of recipes.</summary>
    public const string Folder = "Recipes";

    private static RecipeDefinition[]? _definitions;

    /// <summary>All recipes by block name, loaded once from the content folder.</summary>
    public static IReadOnlyList<RecipeDefinition> Definitions =>
        _definitions ??= Load(EdwinCraft.Core.Blocks.BlockRegistry.ResolveContentRoot());

    private sealed class RecipeFile
    {
        public string? Output { get; set; }
        public int Count { get; set; } = 1;
        public Dictionary<string, int>? Inputs { get; set; }
        public string? Station { get; set; }
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Reads every namespace's recipe files below <paramref name="contentRoot"/>, in namespace and file name order.</summary>
    public static RecipeDefinition[] Load(string contentRoot)
    {
        var definitions = new List<RecipeDefinition>();
        if (!Directory.Exists(contentRoot)) return [];
        foreach (string namespaceDir in Directory.EnumerateDirectories(contentRoot).Order(StringComparer.Ordinal))
        {
            string folder = Path.Combine(namespaceDir, Folder);
            if (!Directory.Exists(folder)) continue;
            foreach (string file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var recipes = System.Text.Json.JsonSerializer.Deserialize<List<RecipeFile>>(File.ReadAllText(file), JsonOptions) ?? [];
                foreach (var recipe in recipes)
                {
                    if (string.IsNullOrWhiteSpace(recipe.Output) || recipe.Count <= 0 || recipe.Inputs is not { Count: > 0 } inputs
                        || inputs.Values.Any(amount => amount <= 0))
                        throw new InvalidDataException($"Recipe without an output, a positive count or inputs in {file}");
                    definitions.Add(new RecipeDefinition(recipe.Output.Trim().ToLowerInvariant(), recipe.Count,
                        inputs.Select(input => (input.Key.Trim().ToLowerInvariant(), input.Value)).ToArray(),
                        string.IsNullOrWhiteSpace(recipe.Station) ? null : recipe.Station.Trim().ToLowerInvariant()));
                }
            }
        }
        return [.. definitions];
    }

    /// <summary>The recipes whose blocks all exist, in <see cref="Definitions"/> order.</summary>
    public static IReadOnlyList<Recipe> Resolve(Func<string, ushort?> idOf) => Resolve(Definitions, idOf);

    /// <summary>Those of <paramref name="definitions"/> whose blocks all exist.</summary>
    public static IReadOnlyList<Recipe> Resolve(IEnumerable<RecipeDefinition> definitions, Func<string, ushort?> idOf)
    {
        var recipes = new List<Recipe>();
        foreach (var (output, count, inputs, station) in definitions)
        {
            if (idOf(output) is not { } outputId || outputId == 0) continue;
            ushort stationId = station == null ? (ushort)0 : idOf(station) ?? 0;
            if (station != null && stationId == 0) continue;
            var resolved = new List<(ushort, int)>();
            foreach (var (block, amount) in inputs)
                if (idOf(block) is { } id && id != 0) resolved.Add((id, amount));
            if (resolved.Count == inputs.Length) recipes.Add(new Recipe(outputId, count, resolved, stationId));
        }
        return recipes;
    }

    /// <summary>How far a station may be, in blocks along each axis from the block the player's eyes are in.</summary>
    public const int StationReach = 4;

    /// <summary>The stations of <paramref name="recipes"/> that stand within <see cref="StationReach"/> of a block.</summary>
    public static IReadOnlySet<ushort> StationsNear(int x, int y, int z, IEnumerable<Recipe> recipes, Func<int, int, int, ushort> getBlock)
    {
        var wanted = recipes.Where(r => r.Station != 0).Select(r => r.Station).ToHashSet();
        var found = new HashSet<ushort>();
        for (int dy = -StationReach; dy <= StationReach && found.Count < wanted.Count; dy++)
        for (int dz = -StationReach; dz <= StationReach; dz++)
        for (int dx = -StationReach; dx <= StationReach; dx++)
            if (getBlock(x + dx, y + dy, z + dz) is var block && wanted.Contains(block)) found.Add(block);
        return found;
    }

    /// <summary>How often a recipe can be made in a row: as long as there are inputs and room for the output.</summary>
    public static int MostCrafts(Inventory inventory, Recipe recipe) =>
        recipe.Inputs.Aggregate((Inventory.MaxCount - inventory.Count(recipe.Output)) / recipe.Count,
            (most, input) => Math.Min(most, inventory.Count(input.Block) / input.Count));

    /// <summary>Whether the inventory holds every input and has room for the whole output.</summary>
    public static bool CanCraft(Inventory inventory, Recipe recipe)
    {
        foreach (var (block, count) in recipe.Inputs)
        {
            // An output that is also an input frees room, but no recipe does that; keep the rule simple.
            if (inventory.Count(block) < count) return false;
        }
        return inventory.Count(recipe.Output) + recipe.Count <= Inventory.MaxCount;
    }

    /// <summary>Crafts once; false (and nothing changes) when <see cref="CanCraft"/> is false.</summary>
    public static bool TryCraft(Inventory inventory, Recipe recipe)
    {
        if (!CanCraft(inventory, recipe)) return false;
        foreach (var (block, count) in recipe.Inputs) inventory.TryTake(block, count);
        inventory.Add(recipe.Output, recipe.Count);
        return true;
    }
}
