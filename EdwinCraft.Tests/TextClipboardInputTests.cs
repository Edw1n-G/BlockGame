using EdwinCraft.Input;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class TextClipboardInputTests
{
    [Fact]
    public void AClipboardWithoutTextIsEmpty()
    {
        string? clipboard = null;
        using var input = new TextClipboardInput(new FakeInput(), () => clipboard, text => clipboard = text);
        var keyboard = Assert.Single(input.Keyboards);
        Assert.Equal("", keyboard.ClipboardText);
        keyboard.ClipboardText = "grün";
        Assert.Equal("grün", clipboard);
        Assert.Equal("grün", keyboard.ClipboardText);
    }

    [Fact]
    public void KeysArePassedOnWithTheKeyboardThatHasTheClipboard()
    {
        var fake = new FakeInput();
        using var input = new TextClipboardInput(fake, () => null, _ => { });
        var keyboard = input.Keyboards[0];
        var seen = new List<(IKeyboard, Key)>();
        keyboard.KeyDown += (from, key, _) => seen.Add((from, key));
        fake.Keyboard.RaiseDown(Key.V);
        fake.Keyboard.PressKey(Key.V);
        Assert.Equal([(keyboard, Key.V)], seen);
        Assert.True(keyboard.IsKeyPressed(Key.V));
    }

    private sealed class FakeInput : IInputContext
    {
        public FakeKeyboard Keyboard { get; } = new();
        public nint Handle => 0;
        public IReadOnlyList<IGamepad> Gamepads => [];
        public IReadOnlyList<IJoystick> Joysticks => [];
        public IReadOnlyList<IKeyboard> Keyboards => [Keyboard];
        public IReadOnlyList<IMouse> Mice => [];
        public IReadOnlyList<IInputDevice> OtherDevices => [];
        public event Action<IInputDevice, bool>? ConnectionChanged { add { } remove { } }
        public void Dispose() { }
    }
}
