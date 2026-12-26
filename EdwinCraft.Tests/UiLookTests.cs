using System.Collections.Immutable;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;
using Egui;

namespace EdwinCraft.Tests;

public sealed class UiLookTests : IDisposable
{
    private readonly string _mods = Directory.CreateTempSubdirectory("ui-mods-").FullName;
    public void Dispose() => Directory.Delete(_mods, recursive: true);

    private void Write(string path, string text)
    {
        path = Path.Combine(_mods, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private ModSet Load() => ModSet.Load(ContentFolders.Root, new ModOptions { Folder = _mods },
        content => ContentFolders.Using(content, () => ContentCheck.Run(content)));

    [Fact]
    public void AModOnOneComputerChangesSingleValuesAndPictures()
    {
        var own = UiLook.Load(ModSet.Load(ContentFolders.Root, new ModOptions()).Content);
        Write("blue/mod.json", """{ "id": "blue", "version": "1.0", "side": "client" }""");
        Write("blue/Changes/core/Ui/theme.json", """{ "colors": { "title": "#3f8fd080" }, "places": { "minimap": { "anchor": "bottom_left", "x": 5 } } }""");
        File.Copy(UiLook.PictureOf(ContentFolders.Of(), "slot_selected"), Path.Combine(_mods, "blue/Changes/core/Ui/slot.png"));
        var set = Load();
        Assert.True(Assert.Single(set.Mods).Loaded);
        var look = UiLook.Load(set.Content);
        Assert.Equal(new UiColor(0x3f, 0x8f, 0xd0, 0x80), look.Colors.Title);
        Assert.Equal(own.Colors.Text, look.Colors.Text);
        Assert.Equal(new UiPlace(UiAnchor.BottomLeft, 5, own.Places.Minimap.Y), look.Places.Minimap);
        Assert.StartsWith(_mods, UiLook.PictureOf(set.Content, "slot"));
        Assert.False(UiLook.PictureOf(set.Content, "frame").StartsWith(_mods));
    }

    [Theory]
    [InlineData("""{ "colors": { "title": "red" } }""")]
    [InlineData("""{ "colors": { "titel": "#ff0000" } }""")]
    [InlineData("""{ "fonts": { "body": "missing.ttf" } }""")]
    [InlineData("""{ "sizes": { "body": 0 } }""")]
    [InlineData("""{ "places": { "chat": { "anchor": "somewhere" } } }""")]
    public void AModWithAMistakeInTheLookIsLeftOut(string change)
    {
        Write("wrong/mod.json", """{ "id": "wrong", "version": "1.0", "side": "client" }""");
        Write("wrong/Changes/core/Ui/theme.json", change);
        var mod = Assert.Single(Load().Mods);
        Assert.False(mod.Loaded);
        Assert.Equal(ModProblemKind.Broken, mod.Problem!.Kind);
    }

    [Theory]
    [InlineData("slot.png")]
    [InlineData("Fonts/VT323.ttf")]
    public void AModWithABrokenFileIsLeftOut(string file)
    {
        Write("wrong/mod.json", """{ "id": "wrong", "version": "1.0", "side": "client" }""");
        Write($"wrong/Changes/core/Ui/{file}", "no such file");
        Assert.Equal(ModProblemKind.Broken, Assert.Single(Load().Mods).Problem!.Kind);
    }

    [Fact]
    public void PlacesStickToTheirPartOfTheScreen()
    {
        var screen = Rect.FromMinSize(new EPos2(0, 0), new EVec2(800, 600));
        var size = new EVec2(100, 50);
        Assert.Equal(new EPos2(10, 20), UiTheme.RectAt(new(UiAnchor.TopLeft, 10, 20), screen, size).Min);
        Assert.Equal(new EPos2(350, 275), UiTheme.RectAt(new(UiAnchor.Center, 0, 0), screen, size).Min);
        Assert.Equal(new EPos2(690, 536), UiTheme.RectAt(new(UiAnchor.BottomRight, -10, -14), screen, size).Min);
        Assert.Equal(new EPos2(350, 550), UiTheme.RectAt(new(UiAnchor.Bottom, 0, 0), screen, size).Min);
    }

    [Theory]
    [InlineData(2, 800, 600, 1)]     // the first window: no room for more
    [InlineData(2, 1280, 900, 1.5)]
    [InlineData(2, 2560, 1440, 2)]
    [InlineData(3, 2560, 1440, 2)]
    [InlineData(1, 2560, 1440, 1)]
    [InlineData(2, 300, 200, 1)]
    public void ALargerUiStillFitsTheWindow(float chosen, float width, float height, float size) => Assert.Equal(size, UiTheme.SizeFor(chosen, width, height));

    [Fact]
    public void ALargerUiGetsTheMouseInItsOwnPoints()
    {
        ImmutableArray<Event> events = [new Event.PointerMoved { Value = new EPos2(300, 400) }, new Event.PointerButton { Pos = new EPos2(300, 400), Pressed = true }];
        var prepared = GameEguiIntegration.Prepare(events, mouseLocked: false, scale: 2);
        Assert.Equal(new EPos2(150, 200), Assert.IsType<Event.PointerMoved>(prepared[0].Inner).Value);
        Assert.Equal(new EPos2(150, 200), Assert.IsType<Event.PointerButton>(prepared[1].Inner).Pos);
    }

    [Fact]
    public void SizeAndFilmGrainAreSaved()
    {
        var settings = new GameSettings();
        Assert.True(settings.FilmGrain);
        Assert.Equal(1, settings.UiSize);
        settings.FilmGrain = false;
        settings.SetUiSize(2.4f);
        string path = Path.Combine(_mods, "settings.json");
        Assert.True(UserSettings.From(settings).TrySave(path));
        var restored = new GameSettings();
        UserSettings.TryLoad(path)!.ApplyTo(restored);
        Assert.False(restored.FilmGrain);
        Assert.Equal(2.5f, restored.UiSize);
        settings.SetUiSize(50);
        Assert.Equal(GameSettings.MaxUiSize, settings.UiSize);
        settings.SetUiSize(float.NaN);
        Assert.Equal(1, settings.UiSize);
    }

    [Fact]
    public void TheMonitorShowsHowThePlayerIs()
    {
        Assert.Equal(ConditionMonitor.Condition.Fine, ConditionMonitor.Of(20));
        Assert.Equal(ConditionMonitor.Condition.Caution, ConditionMonitor.Of(10));
        Assert.Equal(ConditionMonitor.Condition.Danger, ConditionMonitor.Of(4));
        float before = 0;
        for (int i = 0; i <= 1000; i++)
        {
            float height = ConditionMonitor.Curve(i / 1000f);
            Assert.InRange(height, -1, 1);
            Assert.InRange(MathF.Abs(height - before), 0, 0.05f); // no gaps in the line
            before = height;
        }
    }
}
