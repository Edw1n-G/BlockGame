using System.Numerics;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Tests;

public class LooseItemsTests
{
    private bool _loaded = true;
    private readonly HashSet<(int, int, int)> _walls = [];
    private readonly LooseItems _items;

    public LooseItemsTests() => _items = new LooseItems((x, y, z) => !_loaded ? null : y < 0 || _walls.Contains((x, y, z)) ? 1 : 0, (_, _, _) => false);

    private void Run(double seconds)
    {
        for (int i = 0; i < seconds * 60; i++) _items.Step(1 / 60f);
    }

    [Fact]
    public void ThingsFallOntoTheGroundAndLieInOneHeap()
    {
        _items.Drop(new ItemStack(3, 4), new Vector3(0.5f, 40, 0.5f), Vector3.Zero, false);
        _items.Drop(new ItemStack(3, 5), new Vector3(0.9f, 3, 0.5f), Vector3.Zero, false);
        _items.Drop(new ItemStack(4, 1), new Vector3(0.9f, 3, 0.5f), Vector3.Zero, false);
        _items.Drop(default, Vector3.Zero, Vector3.Zero, false);
        Run(5);
        Assert.Equal([(3, 9), (4, 1)], _items.All.Select(i => ((int)i.Item, i.Count)).Order());
        Assert.All(_items.All, i => Assert.Equal(0, i.Position.Y));
        // A block that is built there lifts them up; without it they fall again.
        _walls.Add((0, 0, 0));
        Run(1);
        Assert.All(_items.All, i => Assert.Equal(1, i.Position.Y));
        _walls.Clear();
        Run(1);
        Assert.All(_items.All, i => Assert.Equal(0, i.Position.Y));
    }

    [Fact]
    public void ThrownThingsStopAtAWallAndWaitInUnloadedChunks()
    {
        for (int y = 0; y < 4; y++) _walls.Add((3, y, 0));
        _loaded = false;
        _items.Drop(new ItemStack(3, 1), new Vector3(0.5f, 1.6f, 0.5f), new Vector3(8, 1, 0), true);
        Run(1);
        Assert.Equal(1.6f, _items.All[0].Position.Y);
        _loaded = true;
        Run(2);
        Assert.InRange(_items.All[0].Position.X, 2, 3);
        Assert.Equal(0, _items.All[0].Position.Y);
    }

    [Fact]
    public void TheyArePickedUpAsFarAsThereIsRoom()
    {
        var inventory = new Inventory();
        for (ushort id = 100; id < 99 + Inventory.GridCells; id++) inventory.Add(id);
        inventory.Add(3, Inventory.MaxCount - 4);
        _items.Drop(new ItemStack(3, 6), Vector3.Zero, Vector3.Zero, false);
        Assert.Equal(0, _items.PickUp(new Vector3(5, 0, 0), inventory));
        Assert.Equal(4, _items.PickUp(new Vector3(0.5f, 0, 0), inventory));
        Assert.Equal(2, _items.All[0].Count);
        inventory.TryTake(3, 100);
        Assert.Equal(2, _items.PickUp(new Vector3(0.5f, 0, 0), inventory));
        Assert.Empty(_items.All);

        // What was thrown away comes back only after the player left.
        _items.Drop(new ItemStack(3, 1), Vector3.Zero, Vector3.Zero, true);
        Assert.Equal(0, _items.PickUp(Vector3.Zero, inventory));
        Assert.Equal(0, _items.PickUp(new Vector3(4, 0, 0), inventory));
        Assert.Equal(1, _items.PickUp(Vector3.Zero, inventory));

        // Or after a while, for what a wall stopped at the player's feet.
        _items.Drop(new ItemStack(3, 1), Vector3.Zero, Vector3.Zero, true);
        Run(LooseItems.ThrownSeconds + 0.5);
        Assert.Equal(0, _items.PickUp(Vector3.Zero, inventory));
        Assert.Equal(1, _items.PickUp(Vector3.Zero, inventory));
    }

    [Fact]
    public void TheyAreSavedByNameAlsoThoseOfAMissingMod()
    {
        _items.Load([new(1, 2, 3, "b3", 5), new(1, 2, 3, "x:gone", 2), new(float.NaN, 2, 3, "b3", 5), new(1, 2, 3, "b3", 0), null], name => name == "b3" ? (ushort)3 : null);
        Assert.Equal(5, Assert.Single(_items.All).Count);
        Assert.Equal([new SavedLooseItem(1, 2, 3, "b3", 5), new SavedLooseItem(1, 2, 3, "x:gone", 2)], _items.ToSaved(id => $"b{id}"));
    }

    [Fact]
    public void ACurrentCarriesThingsUntilTheWaterEnds()
    {
        var items = new LooseItems((x, y, _) => y < 0 || y == 0 && x >= 5 ? 1 : 0, (x, y, _) => y == 0 && x < 5, _ => new Vector2(1, 0));
        items.Drop(new ItemStack(3, 1), new Vector3(0.5f, 0.5f, 0.5f), Vector3.Zero, false);
        for (int i = 0; i < 120; i++) items.Step(1 / 60f);
        Assert.Equal(2.5f, items.All[0].Position.X, 0.1f);
        for (int i = 0; i < 600; i++) items.Step(1 / 60f);
        Assert.InRange(items.All[0].Position.X, 4.9f, 5);
        Assert.Equal(0, items.All[0].Position.Y);
    }
}
