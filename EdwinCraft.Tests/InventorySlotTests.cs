using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Input;
using EdwinCraft.Player;

namespace EdwinCraft.Tests;

[Collection("ProcessWide")]
public class InventorySlotTests : IDisposable
{
    private const ushort Tool = 90;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "edwincraft-slots-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    // 50s take 2 x 2 cells, the tool 1 x 3; tens stack to ten.
    private static readonly ItemRules Rules = new(id => id == Tool ? new ItemShape(1, 3, 1) : id is >= 50 and < 60 ? new ItemShape(2, 2, 10) : new ItemShape(1, 1, 10),
        id => id != Tool, ["shovel"], id => id == Tool ? "shovel" : null);

    private static Inventory Player() => Inventory.ForPlayer(Rules);
    private static int Grid(int x, int y) => Inventory.HotbarSlots + y * Inventory.GridWidth + x;
    private static string? NameOf(ushort id) => $"b{id}";
    private static ushort? IdOf(string name) => ushort.TryParse(name[1..], out ushort id) ? id : null;

    private static void FillBar(Inventory inventory)
    {
        for (ushort id = 1; id <= Inventory.HotbarSlots; id++) inventory.Add(id);
    }

    [Fact]
    public void NewItemsFillTheBarThenTheGridAndAToolGoesToItsPlace()
    {
        var inventory = Player();
        inventory.Add(Tool, 2);
        Assert.Equal((new ItemStack(Tool, 1), new ItemStack(Tool, 1)), (inventory.Slots[Inventory.FirstPlace], inventory.Slots[Grid(0, 0)]));
        FillBar(inventory);
        inventory.Add(50);
        // Column by column: there is just room for two by two under the tool.
        Assert.Equal((8, Grid(0, 3)), (inventory.SlotOf(9), inventory.SlotOf(50)));
        inventory.Add(9, 12);
        Assert.Equal((new ItemStack(9, 10), new ItemStack(9, 3)), (inventory.Slots[8], inventory.Slots[Grid(1, 0)]));
        Assert.Equal(Grid(0, 3), inventory.Covering(Grid(1, 4)));
        Assert.Equal(-1, inventory.Covering(Grid(3, 1)));
    }

    [Fact]
    public void WhatHasNoRoomOverflows()
    {
        var inventory = Player();
        FillBar(inventory);
        var lost = new List<ItemStack>();
        inventory.Overflowed += lost.Add;
        // Six by two of them, and the lowest row stays free.
        Assert.Equal(120, inventory.RoomFor(50, 500));
        Assert.Equal(120, inventory.Add(50, 125));
        Assert.Equal([new ItemStack(50, 5)], lost);
        Assert.Equal((12, 0), (inventory.RoomFor(20, 500) / 10, inventory.RoomFor(51)));
        Assert.Equal(0, inventory.Fill(50, 4));
        Assert.Single(lost);
        inventory.Add(Tool);
        inventory.Add(Tool);
        Assert.Equal(new ItemStack(Tool, 1), lost[^1]);
        Assert.True(inventory.TryTake(50, 10));
        Assert.Equal(10, inventory.RoomFor(50, 500));
    }

    [Fact]
    public void ThingsFitOnlyWhereTheyDoNotStickOut()
    {
        var inventory = Player();
        Assert.True(inventory.Fits(50, Grid(10, 3)));
        Assert.False(inventory.Fits(50, Grid(11, 0)) || inventory.Fits(50, Grid(0, 4)) || inventory.Fits(Tool, Grid(0, 3)));
        Assert.True(inventory.Fits(50, 0) && inventory.Fits(Tool, Inventory.FirstPlace));
        Assert.False(inventory.Fits(Tool, 0) || inventory.Fits(1, Inventory.FirstPlace) || inventory.Fits(1, Inventory.HandSlot) || inventory.Fits(0, 0) || inventory.Fits(1, 500) || inventory.Fits(1, -1));
    }

    [Fact]
    public void PuttingDownExchangesOneThingButNotTwo()
    {
        var inventory = Player();
        inventory.LoadStacks([new(Grid(0, 0), "b50", 2), new(Grid(4, 0), "b1", 3), new(Grid(5, 1), "b2", 4)], IdOf);
        Assert.True(inventory.PickUp(Grid(0, 0)));
        Assert.Equal((new ItemStack(50, 2), -1), (inventory.Hand, inventory.Covering(Grid(1, 1))));
        Assert.False(inventory.PickUp(Grid(4, 0))); // The hand is full.
        Assert.False(inventory.PutDown(Grid(4, 0))); // Two things lie there.
        Assert.False(inventory.PutDown(Grid(11, 0)));
        Assert.Equal((new ItemStack(50, 2), 9), (inventory.Hand, inventory.Items.Sum(i => i.Count)));

        Assert.False(inventory.PutDown(Grid(5, 0), 1)); // A part does not change places.
        Assert.True(inventory.PutDown(Grid(5, 0)));
        Assert.Equal((new ItemStack(2, 4), Grid(5, 0)), (inventory.Hand, inventory.Covering(Grid(6, 1))));
        Assert.True(inventory.PutDown(Grid(4, 0)));
        Assert.Equal(new ItemStack(1, 3), inventory.Hand);
        // Moving something by one cell onto its own old place.
        Assert.True(inventory.PutDown(Grid(0, 4)));
        Assert.True(inventory.PickUp(Grid(5, 0)) && inventory.PutDown(Grid(6, 0)));
        Assert.Equal((-1, Grid(6, 0)), (inventory.Covering(Grid(5, 0)), inventory.Covering(Grid(7, 1))));
        Assert.True(inventory.Hand.IsEmpty);
    }

    [Fact]
    public void StacksAreSplitAndMerged()
    {
        var inventory = Player();
        inventory.Add(1, 9);
        var clicks = new ItemClicks(inventory, null);
        ItemSpot At(int slot) => new(false, inventory.Covering(slot), slot);
        clicks.RightClick(At(0));
        Assert.Equal((5, 4), (inventory.Hand.Count, inventory.Slots[0].Count)); // The bigger half.
        clicks.RightClick(At(Grid(3, 3)));
        clicks.Click(At(Grid(3, 3)));
        Assert.Equal((true, 5), (inventory.Hand.IsEmpty, inventory.Slots[Grid(3, 3)].Count));
        inventory.Add(1, 5);
        clicks.Click(At(Grid(3, 3)), split: true);
        Assert.Equal(3, inventory.Hand.Count);
        clicks.Click(At(0)); // Only one has room there.
        Assert.Equal((2, 10), (inventory.Hand.Count, inventory.Slots[0].Count));
        clicks.Click(new ItemSpot(false, -1, null));
        Assert.Equal(2, inventory.Hand.Count);
        inventory.PutAway();
        Assert.Equal((true, 14), (inventory.Hand.IsEmpty, inventory.Count(1)));

        // Using up starts with the wanted stack, then the grid; what is held counts, too.
        inventory.PickUp(0, 2);
        Assert.True(inventory.TryTake(1, 1, preferred: 0));
        Assert.True(inventory.TryTake(1, 5));
        Assert.Equal((7, 8), (inventory.Slots[0].Count, inventory.Count(1)));
        Assert.False(inventory.TryTake(1, 9));
    }

    [Fact]
    public void SendAcrossGoesWhereAThingIsUsedAndBack()
    {
        var inventory = Player();
        FillBar(inventory);
        inventory.Add(10);
        Assert.False(inventory.SendAcross(Grid(0, 0))); // The bar is full.
        Assert.True(inventory.SendAcross(3));
        Assert.Equal(Grid(0, 1), inventory.SlotOf(4));
        Assert.True(inventory.SendAcross(Grid(0, 0)));
        Assert.Equal(3, inventory.SlotOf(10));
        Assert.False(inventory.SendAcross(30));
        inventory.Add(Tool);
        Assert.True(inventory.SendAcross(Inventory.FirstPlace));
        int spare = inventory.SlotOf(Tool);
        Assert.False(inventory.Works(Tool));
        Assert.True(inventory.SendAcross(spare));
        Assert.True(inventory.Works(Tool));
    }

    [Fact]
    public void SwappingChangesNothingWhenOneOfThemHasNoPlace()
    {
        var inventory = Player();
        inventory.LoadStacks([new(0, "b50", 1), new(Grid(0, 0), "b1", 1)], IdOf);
        Assert.True(inventory.Swap(Grid(0, 0), 0));
        Assert.Equal((0, Grid(0, 0)), (inventory.SlotOf(1), inventory.SlotOf(50)));
        inventory.Add(Tool, 2);
        Assert.False(inventory.Swap(inventory.SlotOf(Tool), 0));
        Assert.False(inventory.Swap(0, 999) || inventory.Swap(5, 0));

        // Everything is full: the large thing on the bar has nowhere to go.
        inventory = Player();
        inventory.LoadStacks([new(0, "b50", 1)], IdOf);
        for (ushort id = 100; inventory.RoomFor(id) > 0; id++) inventory.Add(id);
        var before = inventory.Slots.ToArray();
        Assert.False(inventory.Swap(Grid(3, 3), 0));
        Assert.Equal(before, inventory.Slots);
    }

    [Fact]
    public void StacksKeepTheirSlotsWhenSaved()
    {
        var inventory = Player();
        inventory.LoadStacks([new(4, "b5", 10), new(Grid(7, 2), "b50", 2), new(Inventory.FirstPlace, "b90", 1)], IdOf);
        var restored = Player();
        restored.LoadStacks(inventory.ToStacks(NameOf), IdOf);
        Assert.Equal(inventory.Slots, restored.Slots);
        Assert.Equal((4, Grid(7, 2), Inventory.FirstPlace), (restored.SlotOf(5), restored.SlotOf(50), restored.SlotOf(Tool)));
        // Damaged entries are skipped; what cannot lie in its slot, or was in the hand, goes elsewhere.
        restored.LoadStacks([new(0, "b5", 1), new(0, "b6", 2), new(500, "b7", 3), new(2, "b90", 1), new(3, "?", 1), new(4, "b8", -1), new(5, null!, 1), null,
            new(Grid(3, 0), "b50", 1), new(Grid(4, 1), "b9", 25), new(Inventory.HandSlot, "b10", 4)], IdOf);
        Assert.Equal([(5, 1), (6, 2), (7, 3), (9, 25), (10, 4), (50, 1), (Tool, 1)], restored.Items);
        Assert.True(restored.Hand.IsEmpty);
        Assert.Equal((Grid(3, 0), Inventory.FirstPlace), (restored.Covering(Grid(4, 1)), restored.SlotOf(Tool)));
    }

    [Fact]
    public void SortingPacksTheGridAndLeavesTheRest()
    {
        var inventory = Player();
        FillBar(inventory);
        inventory.LoadStacks([new(1, "b1", 3), new(Grid(0, 0), "b7", 4), new(Grid(5, 3), "b7", 4), new(Grid(3, 1), "b50", 1), new(Grid(8, 2), "b90", 1), new(Grid(9, 0), "b7", 4)], IdOf);
        var items = inventory.Items;
        Assert.True(inventory.Sort());
        Assert.Equal(items, inventory.Items);
        Assert.Equal((new ItemStack(1, 3), Grid(0, 0), Grid(0, 3)), (inventory.Slots[1], inventory.SlotOf(Tool), inventory.SlotOf(50)));
        Assert.Equal([10, 2], inventory.Slots.Where(s => s.Item == 7).Select(s => s.Count));
    }

    private sealed class LocalChest(Inventory carried) : IChestMoves
    {
        public Inventory Contents { get; } = new(Rules);
        public void Put(int from, int amount, int? slot) => Give(Chests.Move(Contents, carried.Slots[from].Item, carried.TakeAt(from, amount).Count, slot), from == Inventory.HandSlot);
        public void Take(int slot, int amount, bool intoHand) => Give(Chests.Move(Contents, Contents.Slots[slot].Item, -amount, slot), intoHand);
        private void Give(ItemStack given, bool intoHand)
        {
            if (intoHand) carried.Hold(given.Item, given.Count);
            else carried.Add(given.Item, given.Count);
        }
    }

    [Fact]
    public void ThingsMoveBetweenAChestAndThePlayer()
    {
        var carried = Player();
        FillBar(carried);
        var chest = new LocalChest(carried);
        chest.Contents.Add(50, 3);
        var clicks = new ItemClicks(carried, chest);
        ItemSpot Chest(int cell) => new(true, chest.Contents.Covering(cell), cell);
        ItemSpot Mine(int slot) => new(false, carried.Covering(slot), slot);

        clicks.RightClick(Chest(13)); // Its lower right cell.
        Assert.Equal((2, 1), (carried.Hand.Count, chest.Contents.Count(50)));
        clicks.Click(Mine(Grid(2, 2)));
        clicks.Click(Mine(0));
        clicks.Click(Chest(1)); // In exchange for the large one.
        Assert.Equal((new ItemStack(50, 1), 1), (carried.Hand, chest.Contents.SlotOf(1)));
        clicks.RightClick(Chest(24));
        Assert.True(carried.Hand.IsEmpty);

        clicks.Click(Mine(Grid(2, 2)), across: true);
        Assert.Equal((0, 3), (carried.Count(50), chest.Contents.Count(50)));
        clicks.Click(Chest(24), across: true);
        Assert.Equal(3, carried.Count(50));
        clicks.TakeEverything();
        Assert.Empty(chest.Contents.Items);
        Assert.Equal(12, carried.Items.Sum(i => i.Count));
    }

    [Fact]
    public void AFullPlayerLeavesTheRestInTheChest()
    {
        var carried = Player();
        FillBar(carried);
        carried.Add(50, 119);
        var chest = new LocalChest(carried);
        chest.Contents.Add(50, 8);
        chest.Contents.Add(51, 1);
        carried.Overflowed += _ => Assert.Fail("lost");
        new ItemClicks(carried, chest).TakeEverything();
        Assert.Equal([(50, 7), (51, 1)], chest.Contents.Items);
    }

    [Fact]
    public void TheContentHasAPlaceForEveryKindOfToolAndRoomForEveryItem()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.Equal(["axe", "pickaxe", "shovel"], registry.ItemRules.Places);
        for (ushort id = 1; id < registry.BlockCount; id++) Assert.True(Inventory.ForPlayer(registry.ItemRules).RoomFor(id) > 0, registry.GetBlockName(id));
        Assert.Equal((new ItemShape(1, 3, 1), new ItemShape(2, 2, 1), new ItemShape(1, 1, 100)), (registry.ItemShapeOf(registry.GetBlockId("core:iron_shovel")),
            registry.ItemShapeOf(registry.GetBlockId("core:iron_axe")), registry.ItemShapeOf(registry.GetBlockId("core:stone"))));
    }

    [Fact]
    public void TheWalkingPlayerUsesTheirOwnBarAndItIsSaved()
    {
        using var session = new EngineSession(new GameSettings { RenderDistance = 2, VerticalRenderDistance = 2, MapSize = 1000 });
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        ushort stone = session.BlockRegistry.GetBlockId("core:stone"), snow = session.BlockRegistry.GetBlockId("core:snow");
        ushort flying = player.SelectedBlockId;
        player.ToggleWalkMode();
        Assert.All(player.HotbarLabels, slot => Assert.Equal(0, slot.BlockId));
        Assert.Equal(9, player.HotbarLabels.Count);
        player.Inventory.Add(stone, 5);
        player.Inventory.Add(snow, 6);
        player.CycleBlock(-1);
        Assert.Equal((8, 0), (player.SelectedSlot, player.SelectedBlockId));
        player.CycleBlock(1);
        Assert.Equal(stone, player.SelectedBlockId);

        // A block from the backpack comes into the hand; one the player does not have does not.
        player.Inventory.SendAcross(1);
        Assert.True(player.Choose(snow));
        Assert.Equal((snow, stone), (player.SelectedBlockId, player.Inventory.Slots[9].Item));
        Assert.False(player.Choose(session.BlockRegistry.GetBlockId("core:grass")));

        player.SelectSlot(7);
        Assert.True(player.CaptureSave().TrySave(_root));
        using var again = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        again.Restore(PlayerSave.TryLoad(_root)!);
        Assert.Equal(player.Inventory.Slots, again.Inventory.Slots);
        Assert.Equal(7, again.SelectedSlot);
        again.ToggleWalkMode();
        Assert.Equal(flying, again.SelectedBlockId);
    }

    [Fact]
    public void TheCatalogHasEveryBlockButNoToolsAndNoOpenDoors()
    {
        using var session = new EngineSession(new GameSettings());
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        var registry = session.BlockRegistry;
        Assert.Contains(registry.GetBlockId("core:stone"), player.Choices);
        Assert.DoesNotContain(player.Choices, id => !registry.CanStand(id));
        Assert.Equal(player.Choices.Count, player.Choices.Distinct().Count());
        foreach (ushort id in player.Choices)
        {
            player.Choose(id);
            Assert.Equal(id, player.SelectedBlockId);
        }
    }
}
