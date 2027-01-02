using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Input;
using EdwinCraft.Networking;
using EdwinCraft.Player;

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

    [Theory]
    [InlineData("core:stone", null)]
    [InlineData("core:tree_log", null)]
    [InlineData("core:coal_ore", null)]
    [InlineData("core:iron_ore", "core:stone_pickaxe")]
    [InlineData("core:diamond_ore", "core:iron_pickaxe")]
    [InlineData("core:hard_rock", "core:iron_pickaxe")]
    public void HardBlocksNeedAStrongTool(string name, string? weakest)
    {
        ushort block = Registry.GetBlockId(name);
        Assert.Equal(weakest, Toolbox.Needed(block, Registry) is { } needed ? Registry.GetBlockName(needed.Id) : null);
        Assert.Equal(weakest == null, Toolbox.Breaks(null, block, Registry));
        foreach (var tool in Registry.Tools.Where(tool => tool.Kind == "pickaxe"))
        {
            var inventory = Inventory.ForPlayer(Registry.ItemRules);
            inventory.Add(tool.Id);
            bool strong = weakest == null || tool.Strength >= ToolNamed(weakest).Strength;
            Assert.Equal(strong, Toolbox.Breaks(Toolbox.For(block, inventory, Registry), block, Registry));
        }
    }

    [Fact]
    public void EveryBlockCanBeBrokenWithSomeTool_AndWhatToolsAreMadeOfWithAWeakerOne()
    {
        // But the rock that closes the deep world, which no tool gets through.
        ushort closed = Registry.GetRoleBlock(BlockRoles.ClosedRock);
        Assert.False(Toolbox.Breaks(null, closed, Registry));
        Assert.Null(Toolbox.Needed(closed, Registry));
        for (ushort id = 1; id < Registry.BlockCount; id++)
            if (id != closed) Assert.True(Toolbox.Breaks(null, id, Registry) || Toolbox.Needed(id, Registry) != null, Registry.GetBlockName(id));
        Assert.True(Toolbox.Needed(Registry.GetBlockId("core:iron_ore"), Registry)!.Strength < ToolNamed("core:iron_pickaxe").Strength);
        Assert.True(Toolbox.Needed(Registry.GetBlockId("core:diamond_ore"), Registry)!.Strength < ToolNamed("core:diamond_pickaxe").Strength);
    }

    [Fact]
    public void AWalkingPlayerGetsThroughHardRockOnlyWithAnIronPickaxe()
    {
        ushort rock = Registry.GetBlockId("core:hard_rock");
        var blocks = new ushort[ChunkData.BlockCount];
        Array.Fill(blocks, rock);
        var origin = new ChunkCoord(0, 0, 0, 0);
        _session.ChunkProvider.Chunkdata[origin] = new ChunkData(origin, blocks);
        using var player = new PlayerCharacter(new Vector3(8.5f, 17.7f, 8.5f), new InputManager(), _session.World, _session.Physics, _session.Rules);
        player.Camera.Rotate(0, 89); // Look straight down.
        player.ToggleWalkMode();
        int told = 0;
        player.TooHard += block => { Assert.Equal(rock, block); told++; };
        void Mine(float seconds) { for (float t = 0; t < seconds; t += 0.1f) player.UpdateMining(0.1, held: true); }

        player.Inventory.Add(ToolNamed("core:stone_pickaxe").Id);
        Mine(30);
        Assert.Equal((rock, 1, 0f), (_session.World.GetBlockAt(8, 15, 8), told, player.Mining.Progress));
        Assert.Equal(1, player.ToolWear.Left(ToolNamed("core:stone_pickaxe")));
        player.UpdateMining(0.1, held: false);
        Mine(1);
        Assert.Equal(2, told); // a new try is told again

        player.Inventory.Add(ToolNamed("core:iron_pickaxe").Id);
        Assert.True(player.Inventory.SendAcross(player.Inventory.SlotOf(ToolNamed("core:iron_pickaxe").Id)));
        Mine(1);
        Assert.Equal(rock, _session.World.GetBlockAt(8, 15, 8));
        Mine(1.5f);
        Assert.Equal((0, 2, 1), (_session.World.GetBlockAt(8, 15, 8), told, player.Inventory.Count(rock)));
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
