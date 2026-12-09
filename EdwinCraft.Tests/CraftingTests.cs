using EdwinCraft.Core.Player;

namespace EdwinCraft.Tests;

public class CraftingTests
{
    private static readonly Dictionary<string, ushort> Ids = new()
    {
        ["core:dirt"] = 1, ["core:grass"] = 2, ["core:snow"] = 3, ["core:tree_leaves"] = 5,
        ["core:tree_log"] = 6, ["core:water"] = 7, ["core:wood_planks"] = 8,
    };

    private static IReadOnlyList<Recipe> Recipes() => Crafting.Resolve(name => Ids.TryGetValue(name, out var id) ? id : null);

    private static Recipe Planks => Recipes().Single(r => r.Output == Ids["core:wood_planks"]);

    [Fact]
    public void RecipesWithMissingBlocksAreLeftOut()
    {
        var recipes = Recipes();
        // No lantern in this content: its recipe is skipped, the others stay in order.
        Assert.Equal([Ids["core:wood_planks"], Ids["core:grass"], Ids["core:water"]], recipes.Select(r => r.Output));
        Assert.All(Crafting.Definitions, d => Assert.True(d.Count > 0 && d.Inputs.Length > 0));
    }

    [Fact]
    public void CraftingUsesUpInputsAndAddsTheOutput()
    {
        var inventory = new Inventory();
        inventory.Add(Ids["core:tree_log"], 2);
        Assert.True(Crafting.TryCraft(inventory, Planks));
        Assert.Equal(1, inventory.Count(Ids["core:tree_log"]));
        Assert.Equal(4, inventory.Count(Ids["core:wood_planks"]));
        Assert.True(Crafting.TryCraft(inventory, Planks));
        Assert.Equal(0, inventory.Count(Ids["core:tree_log"]));
        Assert.Equal(8, inventory.Count(Ids["core:wood_planks"]));
        Assert.False(Crafting.TryCraft(inventory, Planks));
        Assert.Equal(8, inventory.Count(Ids["core:wood_planks"]));
    }

    [Fact]
    public void MissingOneInputChangesNothing()
    {
        var grass = Recipes().Single(r => r.Output == Ids["core:grass"]);
        var inventory = new Inventory();
        inventory.Add(Ids["core:dirt"], 3);
        Assert.False(Crafting.CanCraft(inventory, grass));
        Assert.False(Crafting.TryCraft(inventory, grass));
        Assert.Equal(3, inventory.Count(Ids["core:dirt"]));
        inventory.Add(Ids["core:tree_leaves"]);
        Assert.True(Crafting.TryCraft(inventory, grass));
        Assert.Equal(2, inventory.Count(Ids["core:dirt"]));
        Assert.Equal(0, inventory.Count(Ids["core:tree_leaves"]));
        Assert.Equal(1, inventory.Count(Ids["core:grass"]));
    }

    [Fact]
    public void ACraftThatWouldOverflowTheStackIsRefused()
    {
        var inventory = new Inventory();
        inventory.Add(Ids["core:tree_log"]);
        inventory.Add(Ids["core:wood_planks"], Inventory.MaxCount - 3);
        Assert.False(Crafting.TryCraft(inventory, Planks));
        Assert.Equal(1, inventory.Count(Ids["core:tree_log"]));
    }

    [Fact]
    public void TakingSeveralIsAllOrNothing()
    {
        var inventory = new Inventory();
        inventory.Add(4, 3);
        Assert.False(inventory.TryTake(4, 4));
        Assert.Equal(3, inventory.Count(4));
        Assert.True(inventory.TryTake(4, 3));
        Assert.Equal(0, inventory.Count(4));
    }

    [Fact]
    public void RealContentHasPlanksFromLogs()
    {
        var registry = new EdwinCraft.Core.Blocks.BlockRegistry();
        registry.InitializeHeadless(EdwinCraft.Core.Blocks.BlockRegistry.ResolveContentRoot());
        var recipes = Crafting.Resolve(name => registry.TryGetBlockId(name, out ushort id) ? id : null);
        Assert.Contains(recipes, r => registry.GetBlockName(r.Output) == "core:wood_planks");
    }
}
