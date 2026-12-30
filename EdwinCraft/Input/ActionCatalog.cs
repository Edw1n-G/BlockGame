using System.Text.Json;
using EdwinCraft.Core.Content.Mods;
using Silk.NET.Input;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Input;

/// <summary>Groups for the control lists.</summary>
public enum ActionCategory { Movement, Blocks, View, Window, Development, Mods }

/// <summary>
/// One action's default input, the text key of its label for the control lists (Content/Core/Text) and its category.
/// <paramref name="Hint"/> is the text key of a note added after the keys ("(halten)", "Mausrad"). Actions with the
/// same label share one row in the lists; <paramref name="Name"/> is then the text key that tells them apart.
/// </summary>
public sealed record ActionInfo(Actions Action, Key? Key, MouseButton? Mouse, string Label, ActionCategory Category, string? Hint = null,
    string? Name = null)
{
    /// <summary>What the player's settings call it: "OpenMap", or "my_mod:open" for the key of a mod.</summary>
    public string Id { get; init; } = Action.ToString();
}

/// <summary>
/// The single table of actions: <see cref="InputManager"/> takes its default bindings from it, and the start menu and
/// the controls page generate their lists from it, so keys and help cannot drift apart. A player's own keys
/// (<see cref="KeyBindings"/>) replace the defaults and show up in the lists too.
/// </summary>
public static class ActionCatalog
{
    private static readonly ActionInfo[] Own =
    [
        new(Actions.Forward, Key.W, null, "action.move", ActionCategory.Movement, Name: "action.move.forward"),
        new(Actions.Left, Key.A, null, "action.move", ActionCategory.Movement, Name: "action.move.left"),
        new(Actions.Backward, Key.S, null, "action.move", ActionCategory.Movement, Name: "action.move.backward"),
        new(Actions.Right, Key.D, null, "action.move", ActionCategory.Movement, Name: "action.move.right"),
        new(Actions.Up, Key.Space, null, "action.up", ActionCategory.Movement),
        new(Actions.Down, Key.ShiftLeft, null, "action.down", ActionCategory.Movement),
        new(Actions.Sprint, Key.ControlLeft, null, "action.sprint", ActionCategory.Movement),
        new(Actions.ToggleWalkMode, Key.G, null, "action.walk_mode", ActionCategory.Movement),
        new(Actions.DestroyBlock, null, MouseButton.Left, "action.destroy_block", ActionCategory.Blocks),
        new(Actions.PlaceBlock, null, MouseButton.Right, "action.place_block", ActionCategory.Blocks),
        new(Actions.PickBlock, null, MouseButton.Middle, "action.pick_block", ActionCategory.Blocks),
        new(Actions.HotbarSlot1, Key.Number1, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot2, Key.Number2, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot3, Key.Number3, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot4, Key.Number4, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot5, Key.Number5, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot6, Key.Number6, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot7, Key.Number7, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot8, Key.Number8, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.HotbarSlot9, Key.Number9, null, "action.hotbar", ActionCategory.Blocks, "hint.wheel", "action.hotbar.slot"),
        new(Actions.ToggleCrafting, Key.E, null, "action.crafting", ActionCategory.Blocks),
        new(Actions.ToggleInventory, Key.I, null, "action.inventory", ActionCategory.Blocks),
        new(Actions.ToggleGoals, Key.J, null, "action.goals", ActionCategory.View),
        new(Actions.TogglePlaces, Key.O, null, "action.places", ActionCategory.View),
        new(Actions.ToggleVillages, Key.V, null, "action.villages", ActionCategory.View),
        new(Actions.OpenMap, Key.M, null, "action.map", ActionCategory.View),
        new(Actions.Zoom, Key.C, null, "action.zoom", ActionCategory.View, "hint.hold"),
        new(Actions.ToggleThirdPerson, Key.F5, null, "action.third_person", ActionCategory.View),
        new(Actions.Screenshot, Key.F2, null, "action.screenshot", ActionCategory.View),
        new(Actions.ToggleDebugUi, Key.F3, null, "action.debug_ui", ActionCategory.View),
        new(Actions.OpenChat, Key.T, null, "action.chat", ActionCategory.Window),
        new(Actions.ShowPlayers, Key.P, null, "action.players", ActionCategory.Window, "hint.hold"),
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

    // Mods' actions get numbers behind those of the enum. A name keeps its number, whatever is loaded later.
    private const int FirstOfMods = 1000;
    private static readonly List<string> ModNames = [];

    /// <summary>
    /// The actions of the game and, behind them, those of the mods in use. Static because it follows the content of the
    /// process (<see cref="ContentFolders"/>); what a player binds them to is in <see cref="KeyBindings"/>.
    /// </summary>
    public static IReadOnlyList<ActionInfo> All { get; private set; } = Own;

    /// <summary>The action the settings call so; null when there is none.</summary>
    public static ActionInfo? Find(string id) => All.FirstOrDefault(info => info.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private sealed record KeyFile(string? Key, string Label);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// Takes the actions from the mods' <c>Keys/keys.json</c>: name to default key (a name of <see cref="Silk.NET.Input.Key"/>, or none) and
    /// the text key of its label. Afterwards the bindings must be read again (<see cref="KeyBindings.Reload"/>).
    /// </summary>
    public static void UseMods(ContentSet content) => All = Read(content);

    internal static IReadOnlyList<ActionInfo> Read(ContentSet content)
    {
        var all = Own.ToList();
        foreach (var file in content.Files("Keys"))
        {
            try
            {
                foreach (var (name, key) in file.Read(text => JsonSerializer.Deserialize<Dictionary<string, KeyFile>>(text, JsonOptions)) ?? [])
                {
                    string id = $"{file.Namespace}:{name}";
                    Key? usual = Enum.TryParse<Key>(key.Key, ignoreCase: true, out var found) && Enum.IsDefined(found) && found != Key.Unknown ? found : null;
                    if (usual == null && key.Key != null) Console.Error.WriteLine($"[Mods] {id}: there is no key '{key.Key}'");
                    if (!ModNames.Contains(id)) ModNames.Add(id);
                    all.Add(new((Actions)(FirstOfMods + ModNames.IndexOf(id)), usual, null, key.Label ?? id, ActionCategory.Mods) { Id = id });
                }
            }
            catch (InvalidDataException e) { Console.Error.WriteLine($"[Mods] {file.Namespace}: {e.Message}"); }
        }
        return all;
    }

    /// <summary>The action's own name, also where several actions share a label ("Block wählen 3").</summary>
    public static string NameOf(ActionInfo info) => info.Name is { } name ? T(name, info.Action - Actions.HotbarSlot1 + 1) : T(info.Label);

    public static ActionInfo For(Actions action) => All.First(a => a.Action == action);

    /// <summary>
    /// Rows for a control list, in table order: the keys of all actions with the same label, then the label.
    /// </summary>
    public static IReadOnlyList<(string Keys, string Label)> Rows(KeyBindings bindings, Func<ActionInfo, bool>? include = null)
    {
        var rows = new List<(string, string)>();
        foreach (var group in All.Where(a => include?.Invoke(a) ?? true).GroupBy(a => a.Label))
        {
            var chords = group.Select(a => bindings.For(a.Action)).Where(c => c.Count > 0).ToList();
            if (chords.Count == 0) continue;
            // Each action's first key in a run ("W A S D"), further keys behind it.
            var names = chords.Select(c => KeyNames.Name(c[0])).ToList();
            // Consecutive number keys read as a range (1–9); anything else is listed (W A S D).
            bool numberRun = names.Count > 2 && names.All(n => n.Length == 1 && char.IsDigit(n[0]))
                && names.Zip(names.Skip(1)).All(p => p.Second[0] == p.First[0] + 1);
            string keys = numberRun ? $"{names[0]}–{names[^1]}" : string.Join(" ", names);
            foreach (var chord in chords.SelectMany(c => c.Skip(1))) keys += " / " + KeyNames.Name(chord);
            string? hint = group.First().Hint is { } hintKey ? T(hintKey) : null;
            if (hint != null) keys += hint.StartsWith('(') ? " " + hint : ", " + hint;
            rows.Add((keys, T(group.Key)));
        }
        return rows;
    }
}
