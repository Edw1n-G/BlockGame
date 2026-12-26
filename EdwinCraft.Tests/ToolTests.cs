using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

public sealed class ToolTests : IDisposable
{
    private readonly EngineSession _session = new(new GameSettings());
    private BlockRegistry Registry => _session.BlockRegistry;
    public void Dispose() => _session.Dispose();

    private Tool ToolNamed(string name) => Registry.Tools.Single(tool => tool.Id == Registry.GetBlockId(name));

    [Fact]
    public void EveryToolHasBlocksItIsMadeFor()
    {
        Assert.Equal(["axe", "pickaxe", "shovel"], Registry.Tools.Select(tool => tool.Kind).Distinct().Order());
        foreach (var tool in Registry.Tools) Assert.NotEmpty(Registry.GetByTag(tool.MineableTag));
    }

    [Fact]
    public void TheWornToolForTheBlockIsUsed()
    {
        ushort stone = Registry.GetBlockId("core:stone"), dirt = Registry.GetBlockId("core:dirt");
        var inventory = Inventory.ForPlayer(Registry.ItemRules);
        Assert.Null(Toolbox.For(stone, inventory, Registry));

        inventory.Add(ToolNamed("core:iron_shovel").Id);
        Assert.Null(Toolbox.For(stone, inventory, Registry));
        Assert.Equal("shovel", Toolbox.For(dirt, inventory, Registry)?.Kind);

        inventory.Add(ToolNamed("core:stone_pickaxe").Id);
        inventory.Add(ToolNamed("core:wooden_pickaxe").Id);
        // The first one went to its place, the better one waits in the backpack until it is put there.
        inventory.Add(ToolNamed("core:iron_pickaxe").Id);
        Assert.Equal(ToolNamed("core:stone_pickaxe"), Toolbox.For(stone, inventory, Registry));
        Assert.Equal([ToolNamed("core:stone_pickaxe"), ToolNamed("core:iron_shovel")], Toolbox.Best(inventory, Registry));
        Assert.True(inventory.SendAcross(inventory.SlotOf(ToolNamed("core:iron_pickaxe").Id)));
        Assert.Equal(ToolNamed("core:iron_pickaxe"), Toolbox.For(stone, inventory, Registry));
        Assert.Equal(1, inventory.Count(ToolNamed("core:stone_pickaxe").Id));
        Assert.Null(Toolbox.For(0, inventory, Registry));
    }

    [Fact]
    public void SlabsAndStairsBreakWithTheToolOfTheirBlock()
    {
        var inventory = new Inventory();
        inventory.Add(ToolNamed("core:stone_pickaxe").Id);
        Assert.NotNull(Toolbox.For(Registry.GetBlockId("core:stone_slab"), inventory, Registry));
        Assert.NotNull(Toolbox.For(Registry.GetBlockId("core:stone_stairs"), inventory, Registry));
    }

    [Fact]
    public void AToolShortensMining()
    {
        Assert.Equal(BlockMining.BreakSeconds(2) / 2.5f, BlockMining.BreakSeconds(2, 2.5f), 4);
        var mining = new BlockMining();
        Assert.False(mining.Update(0.5f, (0, 0, 0), 2, holding: true, speed: 2));
        Assert.True(mining.Update(0.3f, (0, 0, 0), 2, holding: true, speed: 2));
    }

    [Fact]
    public void BreakingDiamondOreGivesTheDiamond_ButTheOreCanStillBeHeldAsABlock()
    {
        var rules = new BlockRules(_session.World, Registry);
        ushort ore = Registry.GetBlockId("core:diamond_ore"), iron = Registry.GetBlockId("core:iron_ore");
        Assert.Equal(Registry.GetBlockId("core:diamond"), rules.YieldOf(ore));
        Assert.Equal(ore, rules.ItemOf(ore));
        Assert.Equal(iron, rules.YieldOf(iron));
        // A burning furnace is a furnace either way.
        ushort lit = Registry.GetBlockId("core:furnace_lit"), cold = Registry.GetBlockId("core:furnace");
        Assert.Equal((cold, cold), (rules.ItemOf(lit), rules.YieldOf(lit)));
    }

    [Fact]
    public void AToolNeverStandsInTheWorld()
    {
        ushort tool = ToolNamed("core:iron_axe").Id, dirt = Registry.GetBlockId("core:dirt");
        Assert.True(Registry.CanStand(0));
        Assert.True(Registry.CanStand(dirt));
        Assert.False(Registry.CanStand(tool));
        Assert.False(Registry.CanStand((ushort)Registry.BlockCount));
        var rules = new BlockRules(_session.World, Registry);
        var hit = new BlockResult { Hit = true, HitPosition = new(0, 200, 0), HitNormal = new(0, 1, 0) };
        Assert.NotNull(rules.PlacementAt(hit, dirt));
        Assert.Null(rules.PlacementAt(hit, tool));
    }

    [Fact]
    public void AServerRefusesATool()
    {
        ushort tool = ToolNamed("core:iron_axe").Id;
        var changed = new List<ushort>();
        var state = new PlayerSimState { Feet = new Vector3(0, 0, 0) };
        var blocks = new ServerBlocks((_, _, _) => 0, (_, _, _, id) => changed.Add(id), Registry.BlockCount, _ => state, Registry.CanStand);
        blocks.Admit(new ConnectedPlayer(1, new PeerHandle(1), "a", 1), new BlockEditsPacket(1, [new BlockChange(1, 1, 1, tool), new BlockChange(1, 1, 1, Registry.GetBlockId("core:dirt"))]));
        Assert.Equal([Registry.GetBlockId("core:dirt")], changed);
        Assert.Equal(1, blocks.Rejected);
    }
}
