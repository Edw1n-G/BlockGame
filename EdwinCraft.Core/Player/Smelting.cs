using System.Text.Json;
using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Player;

/// <summary>What a furnace makes of one <see cref="Input"/>, and how long that takes.</summary>
public sealed record SmeltingRecipe(ushort Input, ushort Output, int Count, float Seconds);

/// <summary>
/// What can be put into a furnace: the blocks it changes, from <c>Content/&lt;Namespace&gt;/Smelting/*.json</c>, and the
/// fuel, from <c>properties.fuel</c> of the block files. A recipe that names a missing block is left out.
/// </summary>
public sealed class Smelting
{
    /// <summary>Folder of the smelting files in a namespace, each a list of recipes.</summary>
    public const string Folder = "Smelting";

    private readonly Dictionary<ushort, SmeltingRecipe> _byInput = new();
    private readonly Func<ushort, float> _fuelOf;

    /// <param name="fuelOf">Seconds one of a block burns, 0 when it does not. A block with a recipe is never burnt as fuel.</param>
    public Smelting(IEnumerable<SmeltingRecipe> recipes, Func<ushort, float> fuelOf)
    {
        foreach (var recipe in recipes) _byInput[recipe.Input] = recipe;
        _fuelOf = fuelOf;
    }

    /// <summary>Every recipe, by the ID of its input.</summary>
    public IEnumerable<SmeltingRecipe> Recipes => _byInput.Values.OrderBy(r => r.Input);

    public SmeltingRecipe? RecipeFor(ushort block) => _byInput.GetValueOrDefault(block);

    /// <summary>Seconds one of a block keeps the fire burning; 0 when it is no fuel.</summary>
    public float FuelSeconds(ushort block) => _byInput.ContainsKey(block) ? 0 : _fuelOf(block);

    /// <summary>Whether a player can put the block into a furnace.</summary>
    public bool Accepts(ushort block) => block != 0 && (_byInput.ContainsKey(block) || _fuelOf(block) > 0);

    private sealed class RecipeFile
    {
        public string? Input { get; set; }
        public string? Output { get; set; }
        public int Count { get; set; } = 1;
        public float Seconds { get; set; } = 8;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Reads every namespace's smelting files, in namespace and file name order; a later recipe for the same block wins.</summary>
    public static Smelting Load(BlockRegistry registry, string? contentRoot = null)
    {
        string root = contentRoot ?? BlockRegistry.ResolveContentRoot();
        var recipes = new List<SmeltingRecipe>();
        if (Directory.Exists(root))
            foreach (string namespaceDir in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
            {
                string folder = Path.Combine(namespaceDir, Folder);
                if (!Directory.Exists(folder)) continue;
                foreach (string file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                foreach (var recipe in JsonSerializer.Deserialize<List<RecipeFile>>(File.ReadAllText(file), JsonOptions) ?? [])
                {
                    if (string.IsNullOrWhiteSpace(recipe.Input) || string.IsNullOrWhiteSpace(recipe.Output) || recipe.Count is <= 0 or > Inventory.MaxCount || !(recipe.Seconds > 0))
                        throw new InvalidDataException($"Smelting recipe without an input, an output, a possible count or a positive time in {file}");
                    if (registry.TryGetBlockId(recipe.Input, out ushort input) && registry.TryGetBlockId(recipe.Output, out ushort output) && input != 0 && output != 0)
                        recipes.Add(new SmeltingRecipe(input, output, recipe.Count, recipe.Seconds));
                }
            }
        return new Smelting(recipes, registry.GetFuel);
    }
}
