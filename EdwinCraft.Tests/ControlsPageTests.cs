using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.UI.Controls;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class ControlsPageTests
{
    [Fact]
    public void UsageTellsFreeBoundSharedAndHeldKeysApartPerLayer()
    {
        var bindings = new KeyBindings();
        var usage = new KeyUsageMap(bindings);
        Assert.Equal(KeyUse.Free, usage.Of(Key.K, null).Use);
        Assert.Equal(KeyUse.Bound, usage.Of(Key.M, null).Use);

        bindings.Add(Actions.Zoom, Key.M);
        var shared = usage.Of(Key.M, null);
        Assert.Equal(KeyUse.Shared, shared.Use);
        Assert.Equal([Actions.ToggleMinimap, Actions.Zoom], shared.Actions);
        Assert.True(shared.HasOtherKeys);
        Assert.True(usage.Of(Key.C, null).HasOtherKeys);

        bindings.Set(Actions.Screenshot, new KeyChord(Key.K, Key.AltLeft));
        Assert.Equal(KeyUse.Free, usage.Of(Key.K, null).Use);
        Assert.True(usage.Of(Key.AltLeft, null).IsModifier);
        Assert.Equal(KeyUse.Bound, usage.Of(Key.K, Key.AltLeft).Use);
        Assert.Equal(KeyUse.Held, usage.Of(Key.AltLeft, Key.AltLeft).Use);
        Assert.Equal(KeyUse.Free, usage.Of(Key.M, Key.AltLeft).Use);
    }

    [Fact]
    public void AssigningMovesTheActionUnlessItsKeysAreKept()
    {
        var editor = new BindingEditor(new KeyBindings());
        editor.Choose(Key.K);
        editor.Assign(Actions.Zoom);
        Assert.Equal([Key.K], editor.Bindings.For(Actions.Zoom));
        editor.KeepExisting = true;
        editor.Choose(Key.L);
        editor.Assign(Actions.Zoom);
        Assert.Equal([Key.K, Key.L], editor.Bindings.For(Actions.Zoom));
        editor.Undo();
        editor.Undo();
        Assert.Equal([Key.C], editor.Bindings.For(Actions.Zoom));
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void AnyKeyCanBecomeTheHeldKeyOfANewLayer()
    {
        var editor = new BindingEditor(new KeyBindings());
        editor.WaitForLayer();
        editor.Choose(Key.CapsLock);
        Assert.Equal((InputButton)Key.CapsLock, editor.Layer);
        Assert.Contains(Key.CapsLock, editor.Layers);

        editor.WaitForKey(Actions.Zoom);
        editor.Choose(Key.CapsLock); // The held key cannot be combined with itself: keeps waiting.
        Assert.Equal(Actions.Zoom, editor.WaitingAction);
        editor.Choose(MouseButton.Button4);
        Assert.False(editor.IsWaiting);
        Assert.Equal([new KeyChord(MouseButton.Button4, Key.CapsLock)], editor.Bindings.For(Actions.Zoom));
    }

    [Theory]
    [InlineData(KeyboardFormat.Full, true, 105)]
    [InlineData(KeyboardFormat.Full, false, 104)]
    [InlineData(KeyboardFormat.Tenkeyless, true, 88)]
    [InlineData(KeyboardFormat.Tenkeyless, false, 87)]
    [InlineData(KeyboardFormat.Sixty, true, 62)]
    [InlineData(KeyboardFormat.Sixty, false, 61)]
    public void KeyboardsHaveTheUsualKeysWithoutOverlap(KeyboardFormat format, bool iso, int keys)
    {
        var layout = DeviceLayouts.Keyboard(format, iso);
        Assert.Equal(keys, layout.Caps.Count);
        Assert.Equal(keys, layout.Caps.Select(cap => cap.Button).Distinct().Count());
        // An L-shaped key's parts overlap each other but no other key.
        var areas = layout.Caps.SelectMany(cap => cap.Extra is { } extra ? new[] { (cap.Button, Area: cap.Area), (cap.Button, Area: extra) } : [(cap.Button, Area: cap.Area)]).ToList();
        foreach (var (button, a) in areas)
        {
            Assert.True(a.X >= 0 && a.Y >= 0 && a.X + a.Width <= layout.Width && a.Y + a.Height <= layout.Height, $"{button} is outside");
            foreach (var (other, b) in areas)
                Assert.False(button != other && a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height, $"{button} overlaps {other}");
        }
    }

    [Fact]
    public void EveryDrawnKeyHasAName()
    {
        foreach (var cap in DeviceLayouts.Keyboard(KeyboardFormat.Full, true).Caps.Concat(DeviceLayouts.Mouse.Caps))
        {
            Assert.DoesNotMatch("^(key|cap|mouse)[.]", KeyNames.Name(cap.Button));
            Assert.DoesNotMatch("^(key|cap|mouse)[.]", KeyNames.Cap(cap.Button));
            Assert.NotEmpty(KeyNames.Cap(cap.Button));
        }
    }

    [Fact]
    public void AnOpenPageGetsTheInputUntilEscapeClosesIt()
    {
        var input = new InputManager();
        var keyboard = new FakeKeyboard();
        input.InitializeDevices(keyboard, new FakeMouse());
        int paused = 0;
        input.SetActionBindings(Actions.Close, () => paused++);
        string path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new GameSettings();
            var pages = new PageStack(input);
            pages.Open(new ControlsPage(input.Bindings, settings, path));
            input.Bindings.Set(Actions.Zoom, Key.V);
            input.KeyDown(keyboard, Key.Escape, 0);
            Assert.Null(pages.Current);
            Assert.Null(input.RawInput);
            Assert.Equal(0, paused);
            Assert.Equal("V", settings.KeyBindings["Zoom"]);
            Assert.True(File.Exists(path));
            input.KeyDown(keyboard, Key.Escape, 0);
            Assert.Equal(1, paused);
        }
        finally { File.Delete(path); }
    }
}
