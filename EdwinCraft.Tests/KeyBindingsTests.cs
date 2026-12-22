using System.Numerics;
using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class KeyBindingsTests
{
    private static readonly KeyChord AltF = new(Key.F, Key.AltLeft);

    private static (InputManager Input, FakeKeyboard Keyboard, FakeMouse Mouse) Create()
    {
        var input = new InputManager();
        var keyboard = new FakeKeyboard();
        var mouse = new FakeMouse();
        input.InitializeDevices(keyboard, mouse);
        return (input, keyboard, mouse);
    }

    [Fact]
    public void ACombinationNeedsItsHeldKeyAndReplacesThePlainKeyMeanwhile()
    {
        var (input, keyboard, _) = Create();
        int zoom = 0, sprint = 0;
        input.Bindings.Set(Actions.Zoom, AltF);
        input.Bindings.Set(Actions.Sprint, Key.F);
        input.Bindings.Set(Actions.ToggleMouseLock, Key.J);
        input.SetActionBindings(Actions.Zoom, () => zoom++);
        input.SetActionBindings(Actions.Sprint, () => sprint++);

        keyboard.PressKey(Key.F);
        input.KeyDown(keyboard, Key.F, 0);
        Assert.Equal((0, 1), (zoom, sprint));
        Assert.True(input.IsActionPressed(Actions.Sprint));
        Assert.False(input.IsActionPressed(Actions.Zoom));

        keyboard.PressKey(Key.AltLeft);
        input.KeyDown(keyboard, Key.F, 0);
        Assert.Equal((1, 1), (zoom, sprint));
        Assert.False(input.IsActionPressed(Actions.Sprint));
        Assert.True(input.IsActionPressed(Actions.Zoom));
    }

    [Fact]
    public void AHeldKeyDoesNotStopPlainKeysWithoutACombination()
    {
        var (input, keyboard, _) = Create();
        input.Bindings.Set(Actions.Zoom, new KeyChord(Key.F, Key.ControlLeft));
        keyboard.PressKey(Key.ControlLeft);
        keyboard.PressKey(Key.W);
        Assert.True(input.IsActionPressed(Actions.Forward));
        Assert.True(input.IsActionPressed(Actions.Sprint));
    }

    [Fact]
    public void EveryKeyOfAnActionWorksAlsoAcrossKeyboardAndMouse()
    {
        var (input, keyboard, mouse) = Create();
        input.Bindings.Add(Actions.DestroyBlock, Key.X);
        input.Bindings.Add(Actions.DestroyBlock, new KeyChord(MouseButton.Right, Key.AltLeft));
        mouse.PressButton(MouseButton.Left);
        Assert.True(input.IsActionPressed(Actions.DestroyBlock));
        mouse.ReleaseButton(MouseButton.Left);
        Assert.False(input.IsActionPressed(Actions.DestroyBlock));
        keyboard.PressKey(Key.X);
        Assert.True(input.IsActionPressed(Actions.DestroyBlock));

        int destroyed = 0, placed = 0;
        input.SetActionBindings(Actions.DestroyBlock, () => destroyed++);
        input.SetActionBindings(Actions.PlaceBlock, () => placed++);
        keyboard.PressKey(Key.AltLeft);
        mouse.RaiseClick(MouseButton.Right, Vector2.Zero);
        Assert.Equal((1, 0), (destroyed, placed));
    }

    [Fact]
    public void RawInputTakesEveryPressWithoutTriggeringActions()
    {
        var (input, keyboard, mouse) = Create();
        int calls = 0;
        var seen = new List<InputButton>();
        input.SetActionBindings(Actions.ToggleMinimap, () => calls++);
        input.RawInput = seen.Add;
        keyboard.PressKey(Key.W);
        input.KeyDown(keyboard, Key.M, 0);
        mouse.RaiseClick(MouseButton.Button4, Vector2.Zero);
        Assert.Equal([Key.M, MouseButton.Button4], seen);
        Assert.Equal(0, calls);
        Assert.False(input.IsActionPressed(Actions.Forward));
        input.RawInput = null;
        input.KeyDown(keyboard, Key.M, 0);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void SettingsStoreOnlyChangesAndRoundTrip()
    {
        var source = new KeyBindings();
        Assert.Empty(source.ToSettings());
        source.Set(Actions.Zoom, AltF, MouseButton.Button4);
        source.Set(Actions.PlaceBlock, MouseButton.Left, Key.Left);
        source.Set(Actions.Screenshot);
        var stored = source.ToSettings();
        Assert.Equal("AltLeft+F, MouseButton4", stored["Zoom"]);
        Assert.Equal("MouseLeft, Left", stored["PlaceBlock"]);
        Assert.Equal("", stored["Screenshot"]);
        Assert.Equal(3, stored.Count);

        var target = new KeyBindings();
        Assert.Equal(3, target.Apply(stored));
        foreach (var info in ActionCatalog.All) Assert.Equal(source.For(info.Action), target.For(info.Action));
    }

    [Theory]
    [InlineData("71")]
    [InlineData("AltLeft+")]
    [InlineData("F+F")]
    [InlineData("A+B+C")]
    [InlineData("Unknown")]
    public void UnreadableKeysKeepTheDefault(string text)
    {
        var bindings = new KeyBindings();
        Assert.Equal(0, bindings.Apply(new Dictionary<string, string> { ["Zoom"] = text }));
        Assert.Equal([Key.C], bindings.For(Actions.Zoom));
    }

    [Fact]
    public void ThePauseActionNeverLosesItsLastKey()
    {
        var bindings = new KeyBindings();
        Assert.False(bindings.Remove(Actions.Close, Key.Escape));
        bindings.Apply(new Dictionary<string, string> { ["Close"] = "" });
        Assert.Equal([Key.Escape], bindings.For(Actions.Close));
        bindings.Add(Actions.Close, Key.P);
        Assert.True(bindings.Remove(Actions.Close, Key.Escape));
        Assert.Equal([Key.P], bindings.For(Actions.Close));
    }

    [Fact]
    public void SavingControlsKeepsTheOtherSettingsInTheFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            var stored = new GameSettings();
            stored.SetSeed(77);
            Assert.True(UserSettings.From(stored).TrySave(path));

            // As on a server: the running settings hold another world.
            var running = new GameSettings { KeyBindings = new Dictionary<string, string> { ["Zoom"] = "V" }, KeyboardFormat = KeyboardFormat.Sixty, KeyboardIso = false };
            running.SetSeed(5);
            Assert.True(UserSettings.TrySaveControls(running, path));

            var loaded = new GameSettings();
            UserSettings.TryLoad(path)!.ApplyTo(loaded);
            Assert.Equal(77, loaded.Seed);
            Assert.Equal("V", loaded.KeyBindings["Zoom"]);
            Assert.Equal(KeyboardFormat.Sixty, loaded.KeyboardFormat);
            Assert.False(loaded.KeyboardIso);
        }
        finally { File.Delete(path); }
    }
}
