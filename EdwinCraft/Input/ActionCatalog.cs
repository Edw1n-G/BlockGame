using Silk.NET.Input;

namespace EdwinCraft.Input;

/// <summary>Groups for the control lists.</summary>
public enum ActionCategory { Movement, Blocks, View, Window, Development }

/// <summary>
/// One action's default input, its German label for the control lists and its category. <paramref name="Hint"/> is
/// added after the keys ("(halten)", "Mausrad"). Actions with the same label share one row in the lists.
/// </summary>
public sealed record ActionInfo(Actions Action, Key? Key, MouseButton? Mouse, string Label, ActionCategory Category, string? Hint = null);

/// <summary>
/// The single table of actions: <see cref="InputManager"/> takes its default bindings from it, and the start menu and
/// the pause menu generate their control lists from it, so keys and help cannot drift apart. A player's own keys
/// (settings.json "KeyBindings") replace the defaults and show up in the lists too.
/// </summary>
public static class ActionCatalog
{
    public static readonly IReadOnlyList<ActionInfo> All =
    [
        new(Actions.Forward, Key.W, null, "Bewegen", ActionCategory.Movement),
        new(Actions.Left, Key.A, null, "Bewegen", ActionCategory.Movement),
        new(Actions.Backward, Key.S, null, "Bewegen", ActionCategory.Movement),
        new(Actions.Right, Key.D, null, "Bewegen", ActionCategory.Movement),
        new(Actions.Up, Key.Space, null, "Springen / hoch (2×: Fliegen)", ActionCategory.Movement),
        new(Actions.Down, Key.ShiftLeft, null, "Schleichen / runter", ActionCategory.Movement),
        new(Actions.Sprint, Key.ControlLeft, null, "Sprinten", ActionCategory.Movement),
        new(Actions.ToggleWalkMode, Key.G, null, "Laufen oder Fliegen", ActionCategory.Movement),
        new(Actions.DestroyBlock, null, MouseButton.Left, "Block abbauen", ActionCategory.Blocks),
        new(Actions.PlaceBlock, null, MouseButton.Right, "Block setzen", ActionCategory.Blocks),
        new(Actions.PickBlock, null, MouseButton.Middle, "Block aufnehmen", ActionCategory.Blocks),
        new(Actions.HotbarSlot1, Key.Number1, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot2, Key.Number2, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot3, Key.Number3, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot4, Key.Number4, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot5, Key.Number5, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot6, Key.Number6, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot7, Key.Number7, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot8, Key.Number8, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.HotbarSlot9, Key.Number9, null, "Block wählen", ActionCategory.Blocks, "Mausrad"),
        new(Actions.ToggleCrafting, Key.E, null, "Herstellen (beim Laufen)", ActionCategory.Blocks),
        new(Actions.ToggleMinimap, Key.M, null, "Karte", ActionCategory.View),
        new(Actions.Zoom, Key.C, null, "Zoom", ActionCategory.View, "(halten)"),
        new(Actions.ToggleThirdPerson, Key.F5, null, "Dritte Person", ActionCategory.View),
        new(Actions.Screenshot, Key.F2, null, "Screenshot", ActionCategory.View),
        new(Actions.ToggleDebugUi, Key.F3, null, "Infos ein/aus", ActionCategory.View),
        new(Actions.ToggleMouseLock, Key.F, null, "Maus freigeben", ActionCategory.Window),
        new(Actions.Close, Key.Escape, null, "Pause", ActionCategory.Window),
        new(Actions.Fullscreen, Key.F11, null, "Vollbild", ActionCategory.Window),
        new(Actions.Borderless, Key.F12, null, "Randloses Vollbild", ActionCategory.Window),
        new(Actions.ToggleDebugCamera, Key.F1, null, "Debug-Kamera", ActionCategory.Development),
        new(Actions.ToggleWireframe, Key.F9, null, "Drahtgitter", ActionCategory.Development),
        new(Actions.ToggleChunkBorders, Key.F10, null, "Chunk-Grenzen", ActionCategory.Development),
        new(Actions.SendToNodeEditor, Key.F6, null, "Terrain an den Node Editor (Live-Link)", ActionCategory.Development),
        new(Actions.StartNodeEditor, Key.F7, null, "Node Editor starten (Live-Link)", ActionCategory.Development),
        new(Actions.CopyNodeTree, Key.F8, null, "Terrain-Baum kopieren (Live-Link)", ActionCategory.Development),
    ];

    public static ActionInfo For(Actions action) => All.First(a => a.Action == action);

    /// <summary>The Node Editor keys (F6 to F8), only listed while the live link is on.</summary>
    public static bool IsNodeEditorAction(Actions action) =>
        action is Actions.SendToNodeEditor or Actions.StartNodeEditor or Actions.CopyNodeTree;

    /// <summary>
    /// Rows for a control list, in table order: the keys of all actions with the same label, then the label.
    /// <paramref name="key"/> and <paramref name="mouse"/> give the current binding of an action.
    /// </summary>
    public static IReadOnlyList<(string Keys, string Label)> Rows(Func<Actions, Key?> key, Func<Actions, MouseButton?> mouse,
        Func<ActionInfo, bool>? include = null)
    {
        var rows = new List<(string, string)>();
        foreach (var group in All.Where(a => include?.Invoke(a) ?? true).GroupBy(a => a.Label))
        {
            var names = group.Select(a => key(a.Action) is { } k ? KeyName(k) : mouse(a.Action) is { } m ? MouseName(m) : null)
                .Where(n => n != null).Cast<string>().ToList();
            if (names.Count == 0) continue;
            // Consecutive number keys read as a range (1–9); anything else is listed (W A S D).
            bool numberRun = names.Count > 2 && names.All(n => n.Length == 1 && char.IsDigit(n[0]))
                && names.Zip(names.Skip(1)).All(p => p.Second[0] == p.First[0] + 1);
            string keys = numberRun ? $"{names[0]}–{names[^1]}" : string.Join(" ", names);
            string? hint = group.First().Hint;
            if (hint != null) keys += hint.StartsWith('(') ? " " + hint : ", " + hint;
            rows.Add((keys, group.Key));
        }
        return rows;
    }

    /// <summary>German name of a key as printed on a German keyboard.</summary>
    public static string KeyName(Key key) => key switch
    {
        Key.Space => "Leertaste",
        Key.ShiftLeft => "Shift",
        Key.ShiftRight => "Shift rechts",
        Key.ControlLeft => "Strg",
        Key.ControlRight => "Strg rechts",
        Key.AltLeft => "Alt",
        Key.Escape => "Esc",
        Key.Enter => "Eingabe",
        Key.Tab => "Tab",
        >= Key.Number0 and <= Key.Number9 => ((int)(key - Key.Number0)).ToString(),
        _ => key.ToString(),
    };

    public static string MouseName(MouseButton button) => button switch
    {
        MouseButton.Left => "Linke Maustaste",
        MouseButton.Right => "Rechte Maustaste",
        MouseButton.Middle => "Mittlere Maustaste",
        _ => button.ToString(),
    };
}
