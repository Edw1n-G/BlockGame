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
    public void AirAndNonPositiveAmountsAreIgnoredAndCountsAreCapped()
    {
        var inventory = new Inventory();
        inventory.Add(0, 5);
        inventory.Add(1, 0);
        inventory.Add(1, -4);
        Assert.Equal(0, inventory.Count(0));
        Assert.Equal(0, inventory.Count(1));
        inventory.Add(1, Inventory.MaxCount + 50);
        Assert.Equal(Inventory.MaxCount, inventory.Count(1));
    }

    [Fact]
    public void SavedByNameAndRestoredSkippingUnknownBlocks()
    {
        var names = new Dictionary<ushort, string> { [1] = "core:dirt", [4] = "core:stone" };
        var inventory = new Inventory();
        inventory.Add(1, 12);
        inventory.Add(4, 3);
        var saved = inventory.ToNames(id => names.GetValueOrDefault(id));
        saved["core:removed_block"] = 7;
        saved["core:stone"] = 3;

        var restored = new Inventory();
        restored.LoadNames(saved, name => names.FirstOrDefault(p => p.Value == name) is { Value: not null } p ? p.Key : null);
        Assert.Equal(12, restored.Count(1));
        Assert.Equal(3, restored.Count(4));
    }

    [Fact]
    public void PlayerSaveKeepsTheInventory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"inv-{Guid.NewGuid():N}");
        try
        {
            var save = new PlayerSave(1, 2, 3, 0, 0, true, "core:dirt", Inventory: new() { ["core:dirt"] = 5 });
            Assert.True(save.TrySave(dir));
            var loaded = PlayerSave.TryLoad(dir);
            Assert.Equal(5, loaded!.Inventory!["core:dirt"]);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
