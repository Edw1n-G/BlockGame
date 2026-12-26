using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

public class InventoryTests
{
    [Fact]
    public void AddAndTakeCountBlocks()
    {
        var inventory = new Inventory();
        Assert.False(inventory.TryTake(3));
        Assert.Equal(2, inventory.Add(3, 2));
        Assert.True(inventory.TryTake(3));
        Assert.True(inventory.TryTake(3));
        Assert.False(inventory.TryTake(3));
        Assert.Equal(0, inventory.Count(3));
    }

    [Fact]
    public void AirAndNonPositiveAmountsAreIgnoredAndStacksAreCapped()
    {
        var inventory = new Inventory();
        inventory.Add(0, 5);
        inventory.Add(1, 0);
        inventory.Add(1, -4);
        Assert.Equal(0, inventory.Count(0));
        Assert.Equal(0, inventory.Count(1));
        inventory.Add(1, Inventory.MaxCount + 50);
        Assert.Equal((Inventory.MaxCount, 50), (inventory.Slots[0].Count, inventory.Count(1) - Inventory.MaxCount));
    }

    [Fact]
    public void PlayerSaveKeepsTheInventory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"inv-{Guid.NewGuid():N}");
        try
        {
            var save = new PlayerSave(1, 2, 3, 0, 0, true, "core:dirt", Stacks: [new(3, "core:dirt", 5)]);
            Assert.True(save.TrySave(dir));
            var loaded = PlayerSave.TryLoad(dir);
            Assert.Equal([new SavedStack(3, "core:dirt", 5)], loaded!.Stacks);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
