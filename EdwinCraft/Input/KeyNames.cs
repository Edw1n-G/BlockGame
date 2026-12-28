using Silk.NET.Input;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Input;

/// <summary>Names of keys and mouse buttons for the UI: full names for lists, short ones for drawn key caps.</summary>
public static class KeyNames
{
    /// <summary>
    /// What the player's real keyboard prints on a letter or punctuation key. Key codes name positions on a US
    /// keyboard, so without this a German keyboard's Z would be shown as Y. Null (tests) uses the US characters.
    /// Static because the player has one keyboard layout, set once when the window opens.
    /// </summary>
    public static Func<Key, string?>? Printed { get; set; }

    // Text key of the name and, where the cap is shorter, of the cap.
    private static readonly Dictionary<Key, (string Name, string? Cap)> Texts = new()
    {
        [Key.Space] = ("key.space", null),
        [Key.ShiftLeft] = ("key.shift", null),
        [Key.ShiftRight] = ("key.shift_right", "key.shift"),
        [Key.ControlLeft] = ("key.ctrl", null),
        [Key.ControlRight] = ("key.ctrl_right", "key.ctrl"),
        [Key.AltLeft] = ("key.alt", null),
        [Key.AltRight] = ("key.alt_right", null),
        [Key.SuperLeft] = ("key.super", null),
        [Key.SuperRight] = ("key.super_right", "key.super"),
        [Key.Menu] = ("key.menu", null),
        [Key.Escape] = ("key.escape", null),
        [Key.Enter] = ("key.enter", "cap.enter"),
        [Key.Tab] = ("key.tab", null),
        [Key.Backspace] = ("key.backspace", "cap.backspace"),
        [Key.CapsLock] = ("key.caps_lock", "cap.caps_lock"),
        [Key.NumLock] = ("key.num_lock", "cap.num_lock"),
        [Key.ScrollLock] = ("key.scroll_lock", "cap.scroll_lock"),
        [Key.PrintScreen] = ("key.print", "cap.print"),
        [Key.Pause] = ("key.pause", "cap.pause"),
        [Key.Insert] = ("key.insert", null),
        [Key.Delete] = ("key.delete", null),
        [Key.Home] = ("key.home", null),
        [Key.End] = ("key.end", null),
        [Key.PageUp] = ("key.page_up", "cap.page_up"),
        [Key.PageDown] = ("key.page_down", "cap.page_down"),
        [Key.Left] = ("key.left", "cap.left"),
        [Key.Right] = ("key.right", "cap.right"),
        [Key.Up] = ("key.up", "cap.up"),
        [Key.Down] = ("key.down", "cap.down"),
    };

    private static readonly Dictionary<Key, string> UsCharacters = new()
    {
        [Key.Apostrophe] = "'", [Key.Comma] = ",", [Key.Minus] = "-", [Key.Period] = ".", [Key.Slash] = "/",
        [Key.Semicolon] = ";", [Key.Equal] = "=", [Key.LeftBracket] = "[", [Key.BackSlash] = "\\", [Key.RightBracket] = "]",
        [Key.GraveAccent] = "`", [Key.World1] = "<", [Key.World2] = "<",
        [Key.KeypadDecimal] = ".", [Key.KeypadDivide] = "/", [Key.KeypadMultiply] = "*", [Key.KeypadSubtract] = "-",
        [Key.KeypadAdd] = "+", [Key.KeypadEqual] = "=",
    };

    public static string Name(KeyChord chord) =>
        chord.Modifier is { } modifier ? T("key.chord", Name(modifier), Name(chord.Button)) : Name(chord.Button);

    /// <summary>All keys of an action in one text ("G / Alt + F"); a dash when it has none.</summary>
    public static string List(IReadOnlyList<KeyChord> chords) => chords.Count == 0 ? "–" : string.Join(" / ", chords.Select(Name));

    public static string Name(InputButton button) =>
        button.Mouse is { } mouse ? MouseName(mouse) : button.Key is { } key ? KeyName(key) : "";

    /// <summary>The short label on a drawn key.</summary>
    public static string Cap(InputButton button)
    {
        if (button.Mouse is { } mouse)
            return mouse switch
            {
                MouseButton.Left => T("cap.mouse_left"),
                MouseButton.Right => T("cap.mouse_right"),
                MouseButton.Middle => T("cap.mouse_middle"),
                _ => MouseNumber(mouse).ToString(),
            };
        if (button.Key is not { } key) return "";
        if (Texts.TryGetValue(key, out var text)) return T(text.Cap ?? text.Name);
        if (key == Key.KeypadEnter) return T("cap.enter");
        return Character(key);
    }

    private static string KeyName(Key key)
    {
        if (Texts.TryGetValue(key, out var text)) return T(text.Name);
        if (key == Key.KeypadEnter) return T("key.numpad", T("cap.enter"));
        return key is >= Key.Keypad0 and <= Key.KeypadEqual ? T("key.numpad", Character(key)) : Character(key);
    }

    private static string MouseName(MouseButton button) => button switch
    {
        MouseButton.Left => T("mouse.left"),
        MouseButton.Right => T("mouse.right"),
        MouseButton.Middle => T("mouse.middle"),
        _ => T("mouse.other", MouseNumber(button)),
    };

    private static int MouseNumber(MouseButton button) => (int)button + 1;

    private static string Character(Key key)
    {
        // Digits stay digits: some layouts print other characters there (French), but players know the row by number.
        if (key is >= Key.Number0 and <= Key.Number9) return ((int)(key - Key.Number0)).ToString();
        if (key is >= Key.Keypad0 and <= Key.Keypad9) return ((int)(key - Key.Keypad0)).ToString();
        if (key < Key.Escape && Printed?.Invoke(key) is { Length: > 0 } printed) return printed.ToUpperInvariant();
        return UsCharacters.TryGetValue(key, out string? character) ? character : key.ToString();
    }
}
