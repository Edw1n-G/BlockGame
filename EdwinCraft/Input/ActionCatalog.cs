using Silk.NET.Input;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Input;

/// <summary>Groups for the control lists.</summary>
public enum ActionCategory { Movement, Blocks, View, Window, Development }

/// <summary>
/// One action's default input, the text key of its label for the control lists (Content/Core/Text) and its category.
/// <paramref name="Hint"/> is the text key of a note added after the keys ("(halten)", "Mausrad"). Actions with the
/// same label share one row in the lists.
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
        new(Actions.Forward, Key.W, null, "action.move", ActionCategory.Movement),
        new(Actions.Left, Key.A, null, "action.move", ActionCategory.Movement),
        new(Actions.Backward, Key.S, null, "action.move", ActionCategory.Movement),
        new(Actions.Right, Key.D, null, "action.move", ActionCategory.Movement),
        new(Actions.Up, Key.Space, null, "action.up", ActionCategory.Movement),
        new(Actions.Down, Key.ShiftLeft, null, "action.down", ActionCategory.Movement),
        new(Actions.Sprint, Key.ControlLeft, null, "action.sprint", ActionCategory.Movement),
        new(Actions.ToggleWalkMode, Key.G, null, "action.walk_mode", ActionCategory.Movement),
        new(Actions.DestroyBlock, null, MouseButton.Left, "action.destroy_block", ActionCategory.Blocks),
        new(Actions.PlaceBlock, null, MouseButton.Right, "action.place_block", ActionCategory.Blocks),
        new(Actions.PickBlock, null, MouseButton.Middle, "action.pick_block", ActionCategory.Blocks),
        new(Actions.HotbarSlot1, Key.Number1, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot2, Key.Number2, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot3, Key.Number3, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot4, Key.Number4, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot5, Key.Number5, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot6, Key.Number6, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot7, Key.Number7, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot8, Key.Number8, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.HotbarSlot9, Key.Number9, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel"),
        new(Actions.ToggleCrafting, Key.E, null, "action.crafting", ActionCategory.Blocks),
        new(Actions.ToggleMinimap, Key.M, null, "action.minimap", ActionCategory.View),
        new(Actions.Zoom, Key.C, null, "action.zoom", ActionCategory.View, "hint.hold"),
        new(Actions.ToggleThirdPerson, Key.F5, null, "action.third_person", ActionCategory.View),
        new(Actions.Screenshot, Key.F2, null, "action.screenshot", ActionCategory.View),
        new(Actions.ToggleDebugUi, Key.F3, null, "action.debug_ui", ActionCategory.View),
        new(Actions.ToggleMouseLock, Key.F, null, "action.mouse_lock", ActionCategory.Window),
        new(Actions.Close, Key.Escape, null, "action.pause", ActionCategory.Window),
        new(Actions.Fullscreen, Key.F11, null, "action.fullscreen", ActionCategory.Window),
        new(Actions.Borderless, Key.F12, null, "action.borderless", ActionCategory.Window),
        new(Actions.ToggleDebugCamera, Key.F1, null, "action.debug_camera", ActionCategory.Development),
        new(Actions.ToggleWireframe, Key.F9, null, "action.wireframe", ActionCategory.Development),
        new(Actions.ToggleChunkBorders, Key.F10, null, "action.chunk_borders", ActionCategory.Development),
        new(Actions.ToggleLodColors, Key.F4, null, "action.lod_colors", ActionCategory.Development),
        new(Actions.SendToNodeEditor, Key.F6, null, "action.send_to_node_editor", ActionCategory.Development),
        new(Actions.StartNodeEditor, Key.F7, null, "action.start_node_editor", ActionCategory.Development),
        new(Actions.CopyNodeTree, Key.F8, null, "action.copy_node_tree", ActionCategory.Development),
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
            string? hint = group.First().Hint is { } hintKey ? T(hintKey) : null;
            if (hint != null) keys += hint.StartsWith('(') ? " " + hint : ", " + hint;
            rows.Add((keys, T(group.Key)));
        }
        return rows;
    }

    /// <summary>Name of a key as printed on the keyboard of the UI language (texts "key.*").</summary>
    public static string KeyName(Key key) => key switch
    {
        Key.Space => T("key.space"),
        Key.ShiftLeft => T("key.shift"),
        Key.ShiftRight => T("key.shift_right"),
        Key.ControlLeft => T("key.ctrl"),
        Key.ControlRight => T("key.ctrl_right"),
        Key.AltLeft => T("key.alt"),
        Key.Escape => T("key.escape"),
        Key.Enter => T("key.enter"),
        Key.Tab => T("key.tab"),
        >= Key.Number0 and <= Key.Number9 => ((int)(key - Key.Number0)).ToString(),
        _ => key.ToString(),
    };

    public static string MouseName(MouseButton button) => button switch
    {
        MouseButton.Left => T("mouse.left"),
        MouseButton.Right => T("mouse.right"),
        MouseButton.Middle => T("mouse.middle"),
        _ => button.ToString(),
    };
}
