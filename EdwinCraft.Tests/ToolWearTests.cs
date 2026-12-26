using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public sealed class ToolWearTests
{
    private static readonly Tool Weak = new(5, "axe", 2, Uses: 3), Lasting = new(6, "axe", 3);

    [Fact]
    public void AWornToolBreaksAndTheNextOneIsNew()
    {
        var wear = new ToolWear();
        var inventory = new Inventory();
        inventory.Add(Weak.Id, 2);
        Assert.Equal(1, wear.Left(Weak));
        Assert.False(wear.Use(Weak, inventory));
        Assert.False(wear.Use(Weak, inventory));
        Assert.Equal(1 / 3f, wear.Left(Weak), 4);
        Assert.Equal(2, inventory.Count(Weak.Id));
        Assert.True(wear.Use(Weak, inventory));
        Assert.Equal((1, 1f), (inventory.Count(Weak.Id), wear.Left(Weak)));
    }

    [Fact]
    public void TheNextToolOfTheKindTakesThePlaceOfAWornOne()
    {
        var rules = new ItemRules(_ => new ItemShape(1, 2, 1), id => id is not (5 or 6), ["axe"], id => id is 5 or 6 ? "axe" : null);
        var inventory = Inventory.ForPlayer(rules);
        foreach (ushort id in new[] { Weak.Id, Lasting.Id, Weak.Id }) inventory.Add(id);
        var wear = new ToolWear();
        void WearOut() { for (int i = 0; i < Weak.Uses; i++) wear.Use(Weak, inventory); }
        WearOut();
        Assert.Equal((new ItemStack(Weak.Id, 1), 1), (inventory.Slots[Inventory.FirstPlace], inventory.Count(Weak.Id)));
        WearOut();
        Assert.True(inventory.Works(Lasting.Id));
    }

    [Fact]
    public void AToolWithoutUsesLasts()
    {
        var wear = new ToolWear();
        var inventory = new Inventory();
        inventory.Add(Lasting.Id);
        for (int i = 0; i < 5000; i++) Assert.False(wear.Use(Lasting, inventory));
        Assert.Equal((1, 1f), (inventory.Count(Lasting.Id), wear.Left(Lasting)));
    }

    [Fact]
    public void ARepairCostsAtMostHalfOfANewTool()
    {
        const ushort ingot = 10, wood = 11, bench = 12;
        var tool = new Tool(5, "axe", 2, Uses: 100);
        Recipe[] recipes = [new(tool.Id, 1, [(ingot, 4), (wood, 2)], bench)];
        var wear = new ToolWear();
        var inventory = new Inventory();
        inventory.Add(tool.Id);
        Assert.Empty(ToolRepair.For([tool], inventory, wear, recipes));

        wear.Use(tool, inventory);
        // Hardly worn: one of the first ingredient, none of the others.
        Assert.Equal([(ingot, 1)], Assert.Single(ToolRepair.For([tool], inventory, wear, recipes)).Inputs);
        for (int i = 0; i < 95; i++) wear.Use(tool, inventory);
        var repair = Assert.Single(ToolRepair.For([tool], inventory, wear, recipes));
        Assert.Equal([(ingot, 2), (wood, 1)], repair.Inputs);
        Assert.Equal(bench, repair.Station);

        inventory.Add(ingot, 2);
        Assert.False(repair.TryDo(inventory, wear));
        Assert.Equal(2, inventory.Count(ingot));
        inventory.Add(wood, 5);
        Assert.True(repair.TryDo(inventory, wear));
        Assert.Equal((0, 4, 1, 1f), (inventory.Count(ingot), inventory.Count(wood), inventory.Count(tool.Id), wear.Left(tool)));
        Assert.Empty(ToolRepair.For([tool], inventory, wear, recipes));
    }

    [Fact]
    public void EveryToolOfTheContentCanBeRepaired()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        var recipes = Crafting.Resolve(name => registry.TryGetBlockId(name, out ushort id) ? id : null);
        var wear = new ToolWear();
        var inventory = new Inventory();
        foreach (var tool in registry.Tools)
        {
            inventory.Add(tool.Id);
            wear.Use(tool, inventory);
        }
        Assert.Equal(registry.Tools, ToolRepair.For(registry.Tools, inventory, wear, recipes).Select(r => r.Tool));
    }

    [Fact]
    public void WearIsSavedByNameAndBetterToolsLastLonger()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.All(registry.Tools, tool => Assert.True(tool.Uses > 0));
        foreach (var kind in registry.Tools.GroupBy(tool => tool.Kind))
            Assert.Equal(kind.OrderBy(tool => tool.Speed), kind.OrderBy(tool => tool.Uses));

        var tool = registry.Tools[0];
        var inventory = new Inventory();
        inventory.Add(tool.Id);
        var wear = new ToolWear();
        Assert.Null(wear.ToNames(registry));
        wear.Use(tool, inventory);
        var loaded = new ToolWear();
        loaded.LoadNames(wear.ToNames(registry), registry);
        Assert.Equal(wear.Left(tool), loaded.Left(tool));

        // A file that says more than a tool has leaves one last use; what is no tool is skipped.
        loaded.LoadNames(new Dictionary<string, int> { [registry.GetBlockName(tool.Id)!] = 100000, ["core:dirt"] = 5, ["core:gone"] = 5 }, registry);
        Assert.Single(loaded.ToNames(registry)!);
        Assert.True(loaded.Use(tool, inventory));
        loaded.LoadNames(null, registry);
        Assert.Equal(1, loaded.Left(tool));
    }
}
