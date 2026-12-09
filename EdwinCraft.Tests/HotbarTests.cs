using EdwinCraft.Core.Player;

namespace EdwinCraft.Tests;

public class HotbarTests
{
    [Fact]
    public void StartsWithTheFirstNineBlocks()
    {
        Assert.Equal(new ushort[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, new Hotbar(12).Slots);
        Assert.Equal(new ushort[] { 1, 2, 3, 0, 0, 0, 0, 0, 0 }, new Hotbar(3).Slots);
    }

    [Fact]
    public void EmptyAndOutOfRangeSlotsAreIgnored()
    {
        var bar = new Hotbar(3);
        Assert.Equal((ushort)2, bar.SelectSlot(1));
        Assert.Null(bar.SelectSlot(5));
        Assert.Null(bar.SelectSlot(-1));
        Assert.Null(bar.SelectSlot(9));
        Assert.Equal(1, bar.Selected);
    }

    [Fact]
    public void ABlockOffTheBarGoesIntoTheSelectedSlot()
    {
        var bar = new Hotbar(12);
        bar.SelectSlot(4);
        bar.Choose(11);
        Assert.Equal((ushort)11, bar.Slots[4]);
        Assert.Equal(4, bar.Selected);
        // A block already on the bar just moves the selection.
        bar.Choose(2);
        Assert.Equal(1, bar.Selected);
        Assert.Equal((ushort)11, bar.Slots[4]);
        bar.Choose(0);
        Assert.Equal(1, bar.Selected);
    }

    [Fact]
    public void SlotsRoundTripByName()
    {
        string[] names = ["", "core:a", "core:b", "core:c", "core:d", "core:e", "core:f", "core:g", "core:h", "core:i", "core:j", "core:k"];
        string? NameOf(ushort id) => id < names.Length ? names[id] : null;
        ushort? IdOf(string name) { int i = Array.IndexOf(names, name); return i > 0 ? (ushort)i : null; }
        var bar = new Hotbar(11);
        bar.SelectSlot(2);
        bar.Choose(11);
        var saved = bar.ToNames(NameOf);
        var restored = new Hotbar(11);
        restored.LoadNames(saved, IdOf);
        Assert.Equal(bar.Slots, restored.Slots);
        // Unknown names keep the default; a duplicate swaps instead of appearing twice.
        restored.LoadNames(["core:zzz", "core:a"], IdOf);
        Assert.Equal((ushort)2, restored.Slots[0]);
        Assert.Equal((ushort)1, restored.Slots[1]);
        Assert.Equal(9, restored.Slots.Distinct().Count());
    }
}
