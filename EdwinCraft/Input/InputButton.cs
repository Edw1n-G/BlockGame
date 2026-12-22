using Silk.NET.Input;

namespace EdwinCraft.Input;

/// <summary>A key or a mouse button. Its <see cref="Id"/> is the name used in settings.json.</summary>
public readonly record struct InputButton
{
    private const string MousePrefix = "Mouse";

    public Key? Key { get; }
    public MouseButton? Mouse { get; }

    public InputButton(Key key) => Key = key;
    public InputButton(MouseButton button) => Mouse = button;

    public static implicit operator InputButton(Key key) => new(key);
    public static implicit operator InputButton(MouseButton button) => new(button);

    /// <summary>
    /// Mouse buttons carry a prefix ("MouseLeft", "MouseButton4"), because the arrow keys are also called "Left" and
    /// "Right".
    /// </summary>
    public string Id => Mouse is { } button ? MousePrefix + button : Key?.ToString() ?? "";

    /// <summary>Reads an <see cref="Id"/>; a mouse button name without prefix is accepted when no key has that name.</summary>
    public static bool TryParse(string text, out InputButton button)
    {
        text = text.Trim();
        // Enum.TryParse also reads numbers and comma lists; only names are meant here.
        if (text.Length > 0 && text.All(char.IsLetterOrDigit) && !char.IsDigit(text[0]))
        {
            if (Enum.TryParse(text, ignoreCase: true, out Key key) && key != Silk.NET.Input.Key.Unknown)
            {
                button = key;
                return true;
            }
            string name = text.StartsWith(MousePrefix, StringComparison.OrdinalIgnoreCase) ? text[MousePrefix.Length..] : text;
            if (name.Length > 0 && !char.IsDigit(name[0]) && Enum.TryParse(name, ignoreCase: true, out MouseButton mouse) && mouse != MouseButton.Unknown)
            {
                button = mouse;
                return true;
            }
        }
        button = default;
        return false;
    }
}

/// <summary>What triggers an action: a button, alone or while a freely chosen second button is held ("AltLeft+F").</summary>
public readonly record struct KeyChord(InputButton Button, InputButton? Modifier = null)
{
    public static implicit operator KeyChord(Key key) => new(key);
    public static implicit operator KeyChord(MouseButton button) => new(button);

    public string Id => Modifier is { } modifier ? $"{modifier.Id}+{Button.Id}" : Button.Id;

    public static bool TryParse(string text, out KeyChord chord)
    {
        chord = default;
        var parts = text.Split('+');
        if (parts.Length > 2 || !InputButton.TryParse(parts[^1], out var button)) return false;
        if (parts.Length == 1)
        {
            chord = new KeyChord(button);
            return true;
        }
        if (!InputButton.TryParse(parts[0], out var modifier) || modifier == button) return false;
        chord = new KeyChord(button, modifier);
        return true;
    }
}
