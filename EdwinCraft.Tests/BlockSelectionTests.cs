using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public class BlockSelectionTests
{
    [Fact]
    public void HotbarLabelsMatchTheNumberKeySlots()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        var slots = PlayerCharacter.HotbarSlots(registry);
        // The first nine blocks by ID, without ores and crafted blocks (tagged to stay off a new bar).
        var expected = Enumerable.Range(1, registry.BlockCount - 1).Select(id => (ushort)id)
            .Where(id => !registry.HasTag(id, EdwinCraft.Core.Player.Hotbar.NotOnStartingBarTag)).Take(9).ToArray();
        Assert.Equal(expected.Length, slots.Count);
        Assert.DoesNotContain(slots, s => registry.GetBlockName(s.BlockId) is "core:coal_ore" or "core:iron_ore" or "core:iron_block");
        for (int i = 0; i < slots.Count; i++)
        {
            Assert.Equal(i + 1, slots[i].Key);
            Assert.Equal(expected[i], slots[i].BlockId);
            Assert.DoesNotContain(':', slots[i].Label);
            Assert.DoesNotContain('_', slots[i].Label);
        }
        Assert.Contains(slots, s => s.Label == "Stein" && registry.GetBlockName(s.BlockId) == "core:stone");
    }

    [Fact]
    public void HoldingTheBreakButtonRepeatsAfterADelay()
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        var registry = session.BlockRegistry;
        var stone = new ushort[ChunkData.BlockCount];
        Array.Fill(stone, registry.GetBlockId("core:stone"));
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, -1, 0, 0)] = new ChunkData(new ChunkCoord(0, -1, 0, 0), stone);
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = new ChunkData(new ChunkCoord(0, 0, 0, 0));
        var input = new InputManager();
        var mouse = new FakeMouse();
        input.InitializeDevices(new FakeKeyboard(), mouse);
        using var player = new PlayerCharacter(new Vector3(8.5f, 0.5f, 8.5f), input, session.World, session.Physics);
        player.Camera.Rotate(0, 89);
        int Broken() => Enumerable.Range(1, 4).Count(d => session.World.GetBlockAt(8, -d, 8) == 0);
        var events = new List<(Vector3 Position, ushort Id)>();
        player.BlockBroken += (position, id) => events.Add((position, id));

        mouse.PressButton(MouseButton.Left);
        player.UpdateHeldActions(0.2);
        Assert.Equal(0, Broken()); // Still inside the repeat delay.
        player.UpdateHeldActions(0.15);
        Assert.Equal(1, Broken());
        Assert.Equal((new Vector3(8, -1, 8), registry.GetBlockId("core:stone")), Assert.Single(events));
        player.UpdateHeldActions(0.1);
        Assert.Equal(1, Broken());
        player.UpdateHeldActions(0.1);
        Assert.Equal(2, Broken());
        player.UpdateHeldActions(5); // A long frame repeats only once.
        Assert.Equal(3, Broken());

        mouse.ReleaseButton(MouseButton.Left);
        player.UpdateHeldActions(1);
        mouse.PressButton(MouseButton.Left);
        player.UpdateHeldActions(0.2);
        Assert.Equal(3, Broken()); // Releasing resets the delay.
    }

    [Fact]
    public void NumberKeysAndWheelSelectThePlacedBlock()
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        var registry = session.BlockRegistry;
        var stone = new ushort[ChunkData.BlockCount];
        Array.Fill(stone, registry.GetBlockId("core:stone"));
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, -1, 0, 0)] = new ChunkData(new ChunkCoord(0, -1, 0, 0), stone);
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = new ChunkData(new ChunkCoord(0, 0, 0, 0));

        var input = new InputManager();
        var mouse = new FakeMouse();
        input.InitializeDevices(new FakeKeyboard(), mouse);
        using var player = new PlayerCharacter(new Vector3(8.5f, 2, 8.5f), input, session.World, session.Physics);
        player.Camera.Rotate(0, 89); // Look straight down.

        Assert.Equal(registry.GetBlockId("core:dirt"), player.SelectedBlockId);
        Assert.Equal("core:dirt", player.SelectedBlockName);

        int placeable = registry.BlockCount - 1;
        var start = player.Hotbar.Slots.ToArray();
        ushort first = start[0];
        input.KeyDown(null!, Key.Number1, 0);
        Assert.Equal(first, player.SelectedBlockId);
        // The wheel steps by ID through all blocks, but not tools and materials, wrapping around.
        ushort Beside(int id, int step)
        {
            do id = (id - 1 + step + placeable) % placeable + 1; while (!registry.CanStand((ushort)id));
            return (ushort)id;
        }
        player.CycleBlock(-1);
        Assert.Equal(Beside(first, -1), player.SelectedBlockId);
        player.CycleBlock(1);
        Assert.Equal(first, player.SelectedBlockId);
        input.OnMouseWheel(mouse, new ScrollWheel(0, -1));
        Assert.Equal(Beside(first, 1), player.SelectedBlockId);
        input.KeyDown(null!, Key.Number9, 0);
        Assert.Equal(start[8], player.SelectedBlockId);

        ushort snow = registry.GetBlockId("core:snow");
        player.SelectSlot(SlotOf(player, snow));
        input.OnMouseDown(mouse, MouseButton.Right);
        Assert.Equal(snow, session.World.GetBlockAt(8, 0, 8));

        // Middle click picks the aimed block (the snow just placed).
        player.SelectSlot(0);
        input.OnMouseDown(mouse, MouseButton.Middle);
        Assert.Equal(snow, player.SelectedBlockId);
        player.Camera.Rotate(0, -178); // Look straight up at the sky.
        Assert.False(player.PickBlock());
        Assert.Equal(snow, player.SelectedBlockId);
    }

    [Fact]
    public void PlacingABlockOnGrassTurnsItIntoDirt()
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        var registry = session.BlockRegistry;
        ushort grass = registry.GetBlockId("core:grass"), dirt = registry.GetBlockId("core:dirt");
        var ground = new ushort[ChunkData.BlockCount];
        Array.Fill(ground, grass);
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, -1, 0, 0)] = new ChunkData(new ChunkCoord(0, -1, 0, 0), ground);
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = new ChunkData(new ChunkCoord(0, 0, 0, 0));
        var input = new InputManager();
        var mouse = new FakeMouse();
        input.InitializeDevices(new FakeKeyboard(), mouse);
        using var player = new PlayerCharacter(new Vector3(8.5f, 2, 8.5f), input, session.World, session.Physics);
        player.Camera.Rotate(0, 89);

        // Leaves let light through: the grass stays.
        player.SelectSlot(SlotOf(player, registry.GetBlockId("core:tree_leaves")));
        input.OnMouseDown(mouse, MouseButton.Right);
        Assert.Equal(grass, session.World.GetBlockAt(8, -1, 8));

        // Stone on top (placed on the leaves' neighbour column) covers the grass.
        player.Camera.Position = new Vector3(5.5f, 2, 5.5f);
        player.SelectSlot(SlotOf(player, registry.GetBlockId("core:stone")));
        input.OnMouseDown(mouse, MouseButton.Right);
        Assert.Equal(registry.GetBlockId("core:stone"), session.World.GetBlockAt(5, 0, 5));
        Assert.Equal(dirt, session.World.GetBlockAt(5, -1, 5));
    }

    private static int SlotOf(PlayerCharacter player, ushort blockId)
    {
        int slot = player.Hotbar.Slots.ToList().IndexOf(blockId);
        Assert.True(slot >= 0, $"block {blockId} is not on the starting hotbar");
        return slot;
    }
}
