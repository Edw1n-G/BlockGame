using System.Numerics;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Input;
using EdwinCraft.Player;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public class InventorySlotTests : IDisposable
{
    private const ushort Tool = 90;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "edwincraft-slots-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static Inventory Player() => Inventory.ForPlayer(id => id != Tool);
    private static string? NameOf(ushort id) => $"b{id}";
    private static ushort? IdOf(string name) => ushort.TryParse(name[1..], out ushort id) ? id : null;

    [Fact]
    public void NewItemsFillTheBarThenTheBackpackAndToolsSkipTheBar()
    {
        var inventory = Player();
        inventory.Add(Tool);
        Assert.Equal(Inventory.HotbarSlots, inventory.SlotOf(Tool));
        for (ushort id = 1; id <= 10; id++) inventory.Add(id, id);
        Assert.Equal((0, 8, 10), (inventory.SlotOf(1), inventory.SlotOf(9), inventory.SlotOf(10)));
        inventory.Add(9, 5);
        Assert.Equal(new ItemStack(9, 14), inventory.Slots[8]);
        Assert.Equal(Inventory.MaxCount, inventory.Add(9, int.MaxValue));
    }

    [Fact]
    public void SwappingMovesStacksButNoToolOntoTheBar()
    {
        var inventory = Player();
        inventory.Add(1, 3);
        inventory.Add(2, 4);
        inventory.Add(Tool);
        Assert.True(inventory.Swap(0, 20));
        Assert.Equal((true, 20), (inventory.Slots[0].IsEmpty, inventory.SlotOf(1)));
        Assert.True(inventory.Swap(1, 20));
        Assert.Equal((new ItemStack(1, 3), new ItemStack(2, 4)), (inventory.Slots[1], inventory.Slots[20]));
        int tool = inventory.SlotOf(Tool);
        Assert.False(inventory.Swap(tool, 0));
        Assert.False(inventory.Swap(1, tool)); // The tool would come back onto the bar.
        Assert.False(inventory.Swap(1, 99));
        Assert.Equal(3, inventory.Items.Count);
    }

    [Fact]
    public void SendAcrossGoesBetweenBarAndBackpack()
    {
        var inventory = Player();
        for (ushort id = 1; id <= 10; id++) inventory.Add(id);
        Assert.False(inventory.SendAcross(9)); // The bar is full.
        Assert.True(inventory.SendAcross(3));
        Assert.Equal(10, inventory.SlotOf(4));
        Assert.True(inventory.SendAcross(9));
        Assert.Equal(3, inventory.SlotOf(10));
        Assert.False(inventory.SendAcross(30));
        inventory.Add(Tool);
        inventory.TryTake(1);
        Assert.False(inventory.SendAcross(inventory.SlotOf(Tool)));
    }

    [Fact]
    public void AFullInventoryGrowsByARowAndLosesNothing()
    {
        var inventory = Player();
        for (ushort id = 1; id <= Inventory.PlayerSlots; id++) inventory.Add(id);
        Assert.Equal(Inventory.PlayerSlots, inventory.Slots.Count);
        inventory.Add(200, 7);
        Assert.Equal((Inventory.PlayerSlots + Inventory.RowSlots, 7), (inventory.Slots.Count, inventory.Count(200)));
        var restored = Player();
        restored.LoadStacks(inventory.ToStacks(NameOf), IdOf);
        Assert.Equal(inventory.Items, restored.Items);
        Assert.True(inventory.TryTake(200, 7));
        Assert.Equal(Inventory.PlayerSlots, inventory.Slots.Count);
    }

    [Fact]
    public void StacksKeepTheirSlotsWhenSaved()
    {
        var inventory = Player();
        inventory.Add(5, 12);
        inventory.Add(6, 2);
        inventory.Swap(0, 31);
        var restored = Player();
        restored.LoadStacks(inventory.ToStacks(NameOf), IdOf);
        Assert.Equal(inventory.Slots, restored.Slots);
        // Damaged entries are skipped; a slot that is taken, missing or not allowed is replaced by an empty one.
        restored.LoadStacks([new(0, "b5", 1), new(0, "b6", 2), new(500, "b7", 3), new(2, "b90", 1), new(3, "?", 1), new(4, "b8", -1), new(5, null!, 1), null], IdOf);
        Assert.Equal([(5, 1), (6, 2), (7, 3), (Tool, 1)], restored.Items);
        Assert.True(restored.SlotOf(Tool) >= Inventory.HotbarSlots);
    }

    [Fact]
    public void ASaveWithoutSlotsPutsItemsWhereTheBarHadThem()
    {
        var inventory = Player();
        inventory.LoadNames(new Dictionary<string, int> { ["b3"] = 4, ["b7"] = 5, ["b8"] = 0 }, IdOf, ["b1", null, "b7", "b8"]);
        Assert.Equal((2, 0), (inventory.SlotOf(7), inventory.SlotOf(3)));
        Assert.Equal(2, inventory.Items.Count);
    }

    [Fact]
    public void AHeldStackStaysInItsSlotUntilItIsPutDown()
    {
        var inventory = Player();
        inventory.Add(1, 3);
        var mover = new SlotMover();
        mover.Click(inventory, 4);
        Assert.Null(mover.Held);
        mover.Click(inventory, 0);
        Assert.Equal((0, 0), (mover.Held, inventory.SlotOf(1)));
        mover.Click(inventory, 15);
        Assert.Equal((null, 15), (mover.Held, inventory.SlotOf(1)));
        mover.Take(inventory, 15);
        mover.Drop();
        mover.Click(inventory, 20);
        Assert.Equal(15, inventory.SlotOf(1));
    }

    [Fact]
    public void TheWalkingPlayerUsesTheirOwnBarAndItIsSaved()
    {
        using var session = new EngineSession(new GameSettings { RenderDistance = 2, VerticalRenderDistance = 2, MapSize = 1000 });
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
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
        using var again = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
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
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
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
