namespace EdwinCraft.Core.Player;

/// <summary>A crafting recipe resolved to block IDs: uses up <see cref="Inputs"/> and adds <see cref="Count"/> of <see cref="Output"/>.</summary>
public sealed record Recipe(ushort Output, int Count, IReadOnlyList<(ushort Block, int Count)> Inputs);

/// <summary>
/// Turns carried blocks into other blocks (walking/survival only; flying has every block anyway).
/// Recipes are written with block names, so a recipe whose blocks are missing from the content is simply left out.
/// </summary>
public static class Crafting
{
    /// <summary>Recipe files: <c>Content/&lt;Namespace&gt;/Recipes/*.json</c>, each a list of recipes.</summary>
    public const string Folder = "Recipes";

    private static (string Output, int Count, (string Block, int Count)[] Inputs)[]? _definitions;

    /// <summary>All recipes by block name (output, how many it makes, what it uses up), loaded once from the content folder.</summary>
    public static IReadOnlyList<(string Output, int Count, (string Block, int Count)[] Inputs)> Definitions =>
        _definitions ??= Load(EdwinCraft.Core.Blocks.BlockRegistry.ResolveContentRoot());

    private sealed class RecipeFile
    {
        public string? Output { get; set; }
        public int Count { get; set; } = 1;
        public Dictionary<string, int>? Inputs { get; set; }
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Reads every namespace's recipe files below <paramref name="contentRoot"/>, in namespace and file name order.</summary>
    public static (string Output, int Count, (string Block, int Count)[] Inputs)[] Load(string contentRoot)
    {
        var definitions = new List<(string, int, (string, int)[])>();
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
                    definitions.Add((recipe.Output.Trim().ToLowerInvariant(), recipe.Count,
                        inputs.Select(input => (input.Key.Trim().ToLowerInvariant(), input.Value)).ToArray()));
                }
            }
        }
        return [.. definitions];
    }

    /// <summary>The recipes whose blocks all exist, in <see cref="Definitions"/> order.</summary>
    public static IReadOnlyList<Recipe> Resolve(Func<string, ushort?> idOf) => Resolve(Definitions, idOf);

    /// <summary>Those of <paramref name="definitions"/> whose blocks all exist.</summary>
    public static IReadOnlyList<Recipe> Resolve(IEnumerable<(string Output, int Count, (string Block, int Count)[] Inputs)> definitions, Func<string, ushort?> idOf)
    {
        var recipes = new List<Recipe>();
        foreach (var (output, count, inputs) in definitions)
        {
            if (idOf(output) is not { } outputId || outputId == 0) continue;
            var resolved = new List<(ushort, int)>();
            foreach (var (block, amount) in inputs)
                if (idOf(block) is { } id && id != 0) resolved.Add((id, amount));
            if (resolved.Count == inputs.Length) recipes.Add(new Recipe(outputId, count, resolved));
        }
        return recipes;
    }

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
