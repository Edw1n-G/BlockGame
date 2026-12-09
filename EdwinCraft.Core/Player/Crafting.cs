namespace EdwinCraft.Core.Player;

/// <summary>A crafting recipe resolved to block IDs: uses up <see cref="Inputs"/> and adds <see cref="Count"/> of <see cref="Output"/>.</summary>
public sealed record Recipe(ushort Output, int Count, IReadOnlyList<(ushort Block, int Count)> Inputs);

/// <summary>
/// Turns carried blocks into other blocks (walking/survival only; flying has every block anyway).
/// Recipes are written with block names, so a recipe whose blocks are missing from the content is simply left out.
/// </summary>
public static class Crafting
{
    /// <summary>All recipes by block name: output, how many it makes, and what it uses up.</summary>
    public static readonly (string Output, int Count, (string Block, int Count)[] Inputs)[] Definitions =
    [
        ("core:wood_planks", 4, [("core:tree_log", 1)]),
        ("core:grass", 1, [("core:dirt", 1), ("core:tree_leaves", 1)]),
        ("core:water", 1, [("core:snow", 1)]),
        ("core:lantern", 1, [("core:wood_planks", 3), ("core:tree_leaves", 1)]),
    ];

    /// <summary>The recipes whose blocks all exist, in <see cref="Definitions"/> order.</summary>
    public static IReadOnlyList<Recipe> Resolve(Func<string, ushort?> idOf)
    {
        var recipes = new List<Recipe>();
        foreach (var (output, count, inputs) in Definitions)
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
