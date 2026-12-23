using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Input;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public sealed class ItemInfoTests
{
    [Theory]
    [InlineData("Eisenspitzhacke", "spitz", true)]
    [InlineData("Treppe aus poliertem Stein", "stein treppe", true)]
    [InlineData("Tür", "tur", true)]
    [InlineData("Tür", "TÜR", true)]
    [InlineData("Truhe", "", true)]
    [InlineData("Truhe", "tür", false)]
    [InlineData("Steintreppe", "stein holz", false)]
    public void TheSearchLooksForEveryWord(string name, string search, bool found) => Assert.Equal(found, ItemInfo.Matches(name, search));

    [Fact]
    public void AnItemTellsWhatItIsGoodFor()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        var info = new ItemInfo(registry, new HudState());
        ushort Id(string name) => registry.GetBlockId(name);
        Assert.Contains(info.Lines(Id("core:iron_pickaxe")), line => line.Contains("Stein"));
        Assert.Contains(info.Lines(Id("core:apple")), line => line.Contains("Herzen"));
        // Wood burns and is cut with an axe.
        Assert.Equal(2, info.Lines(Id("core:tree_log")).Count);
        Assert.Empty(info.Lines(Id("core:water")));
        Assert.False(info.Matches(0, ""));
    }

    [Fact]
    public void KeysTriggerNothingWhileTextIsTyped()
    {
        var input = new InputManager();
        int opened = 0;
        input.SetActionBindings(Actions.ToggleInventory, () => opened++);
        input.TypingText = true;
        input.KeyDown(null!, Key.I, 0);
        Assert.Equal(0, opened);
        input.TypingText = false;
        input.KeyDown(null!, Key.I, 0);
        Assert.Equal(1, opened);
    }
}
