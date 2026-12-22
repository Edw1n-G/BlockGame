using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using Silk.NET.Input;

namespace EdwinCraft.Graphics.UI.Controls;

/// <summary>A rectangle in key units: 1 is the pitch of a letter key.</summary>
public readonly record struct UnitRect(float X, float Y, float Width, float Height);

/// <summary>One drawn key. <paramref name="Extra"/> is the second part of the L-shaped ISO Enter.</summary>
public sealed record KeyCap(InputButton Button, UnitRect Area, UnitRect? Extra = null);

/// <summary>The keys of a drawn device and its size in key units.</summary>
public sealed record DeviceLayout(IReadOnlyList<KeyCap> Caps, float Width, float Height);

/// <summary>Where the keys sit on keyboards of different sizes and on a mouse. Positions only, no drawing.</summary>
public static class DeviceLayouts
{
    private const float BlockGap = 0.25f;
    private const float MainWidth = 15;
    private const float NavigationX = MainWidth + BlockGap;
    private const float NumpadX = NavigationX + 3 + BlockGap;

    /// <summary>The key left of Y/Z on ISO keyboards: GLFW calls it World2 on Windows and World1 elsewhere.</summary>
    public static Key IsoKey { get; } = OperatingSystem.IsWindows() ? Key.World2 : Key.World1;

    public static DeviceLayout Keyboard(KeyboardFormat format, bool iso)
    {
        var caps = new List<KeyCap>();
        // The smallest keyboards have no function row, so their main block starts at the top.
        float top = format == KeyboardFormat.Sixty ? 0 : 1 + BlockGap;
        AddMainBlock(caps, top, iso);
        if (format != KeyboardFormat.Sixty)
        {
            AddFunctionRow(caps);
            AddNavigation(caps, top);
        }
        if (format == KeyboardFormat.Full) AddNumpad(caps, top);
        float width = format switch { KeyboardFormat.Full => NumpadX + 4, KeyboardFormat.Tenkeyless => NavigationX + 3, _ => MainWidth };
        return new DeviceLayout(caps, width, top + 5);
    }

    public static DeviceLayout Mouse { get; } = new(
    [
        new(MouseButton.Left, new(0, 0, 1.6f, 2.4f)),
        new(MouseButton.Middle, new(1.6f, 0.4f, 0.9f, 1.6f)),
        new(MouseButton.Right, new(2.5f, 0, 1.6f, 2.4f)),
        // The side buttons of common mice: 5 (forward) sits in front of 4 (back).
        new(MouseButton.Button5, new(0, 2.6f, 0.9f, 1)),
        new(MouseButton.Button4, new(0, 3.6f, 0.9f, 1)),
    ], 4.1f, 6.25f);

    private static void AddMainBlock(List<KeyCap> caps, float top, bool iso)
    {
        Row(caps, 0, top, (Key.GraveAccent, 1), (Key.Number1, 1), (Key.Number2, 1), (Key.Number3, 1), (Key.Number4, 1), (Key.Number5, 1),
            (Key.Number6, 1), (Key.Number7, 1), (Key.Number8, 1), (Key.Number9, 1), (Key.Number0, 1), (Key.Minus, 1), (Key.Equal, 1), (Key.Backspace, 2));
        Row(caps, 0, top + 1, (Key.Tab, 1.5f), (Key.Q, 1), (Key.W, 1), (Key.E, 1), (Key.R, 1), (Key.T, 1), (Key.Y, 1), (Key.U, 1),
            (Key.I, 1), (Key.O, 1), (Key.P, 1), (Key.LeftBracket, 1), (Key.RightBracket, 1));
        Row(caps, 0, top + 2, (Key.CapsLock, 1.75f), (Key.A, 1), (Key.S, 1), (Key.D, 1), (Key.F, 1), (Key.G, 1), (Key.H, 1), (Key.J, 1),
            (Key.K, 1), (Key.L, 1), (Key.Semicolon, 1), (Key.Apostrophe, 1));
        if (iso)
        {
            Row(caps, 12.75f, top + 2, (Key.BackSlash, 1));
            caps.Add(new(Key.Enter, new(13.75f, top + 1, 1.25f, 2), Extra: new(13.5f, top + 1, 1.5f, 1)));
            Row(caps, 0, top + 3, (Key.ShiftLeft, 1.25f), (IsoKey, 1));
        }
        else
        {
            Row(caps, 13.5f, top + 1, (Key.BackSlash, 1.5f));
            Row(caps, 12.75f, top + 2, (Key.Enter, 2.25f));
            Row(caps, 0, top + 3, (Key.ShiftLeft, 2.25f));
        }
        Row(caps, 2.25f, top + 3, (Key.Z, 1), (Key.X, 1), (Key.C, 1), (Key.V, 1), (Key.B, 1), (Key.N, 1), (Key.M, 1), (Key.Comma, 1),
            (Key.Period, 1), (Key.Slash, 1), (Key.ShiftRight, 2.75f));
        Row(caps, 0, top + 4, (Key.ControlLeft, 1.25f), (Key.SuperLeft, 1.25f), (Key.AltLeft, 1.25f), (Key.Space, 6.25f), (Key.AltRight, 1.25f),
            (Key.SuperRight, 1.25f), (Key.Menu, 1.25f), (Key.ControlRight, 1.25f));
    }

    private static void AddFunctionRow(List<KeyCap> caps)
    {
        Row(caps, 0, 0, (Key.Escape, 1));
        Row(caps, 2, 0, (Key.F1, 1), (Key.F2, 1), (Key.F3, 1), (Key.F4, 1));
        Row(caps, 6.5f, 0, (Key.F5, 1), (Key.F6, 1), (Key.F7, 1), (Key.F8, 1));
        Row(caps, 11, 0, (Key.F9, 1), (Key.F10, 1), (Key.F11, 1), (Key.F12, 1));
    }

    private static void AddNavigation(List<KeyCap> caps, float top)
    {
        Row(caps, NavigationX, 0, (Key.PrintScreen, 1), (Key.ScrollLock, 1), (Key.Pause, 1));
        Row(caps, NavigationX, top, (Key.Insert, 1), (Key.Home, 1), (Key.PageUp, 1));
        Row(caps, NavigationX, top + 1, (Key.Delete, 1), (Key.End, 1), (Key.PageDown, 1));
        Row(caps, NavigationX + 1, top + 3, (Key.Up, 1));
        Row(caps, NavigationX, top + 4, (Key.Left, 1), (Key.Down, 1), (Key.Right, 1));
    }

    private static void AddNumpad(List<KeyCap> caps, float top)
    {
        Row(caps, NumpadX, top, (Key.NumLock, 1), (Key.KeypadDivide, 1), (Key.KeypadMultiply, 1), (Key.KeypadSubtract, 1));
        Row(caps, NumpadX, top + 1, (Key.Keypad7, 1), (Key.Keypad8, 1), (Key.Keypad9, 1));
        Row(caps, NumpadX, top + 2, (Key.Keypad4, 1), (Key.Keypad5, 1), (Key.Keypad6, 1));
        Row(caps, NumpadX, top + 3, (Key.Keypad1, 1), (Key.Keypad2, 1), (Key.Keypad3, 1));
        Row(caps, NumpadX, top + 4, (Key.Keypad0, 2), (Key.KeypadDecimal, 1));
        caps.Add(new(Key.KeypadAdd, new(NumpadX + 3, top + 1, 1, 2)));
        caps.Add(new(Key.KeypadEnter, new(NumpadX + 3, top + 3, 1, 2)));
    }

    private static void Row(List<KeyCap> caps, float x, float y, params ReadOnlySpan<(Key Key, float Width)> keys)
    {
        foreach (var (key, width) in keys)
        {
            caps.Add(new(key, new(x, y, width, 1)));
            x += width;
        }
    }
}
