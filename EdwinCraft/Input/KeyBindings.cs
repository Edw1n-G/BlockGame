namespace EdwinCraft.Input;

/// <summary>
/// Which chords trigger which action. An action can have several chords or none, and a chord can trigger several
/// actions. Starts with the defaults of <see cref="ActionCatalog"/>; settings.json stores only the differences.
/// </summary>
public sealed class KeyBindings
{
    private readonly Dictionary<Actions, IReadOnlyList<KeyChord>> _chords = new();
    // Modifiers per button: tells a plain press from a combination without searching all actions on every poll.
    private readonly Dictionary<InputButton, HashSet<InputButton>> _modifiersOf = new();

    public KeyBindings() => ResetToDefaults();

    /// <summary>Goes up with every change, so views can rebuild what they derived.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<KeyChord> For(Actions action) => _chords.TryGetValue(action, out var chords) ? chords : [];

    /// <summary>Actions on exactly this chord, in catalog order.</summary>
    public IReadOnlyList<Actions> ActionsOn(KeyChord chord) =>
        [.. ActionCatalog.All.Select(info => info.Action).Where(action => For(action).Contains(chord))];

    /// <summary>All buttons used as the held part of a combination.</summary>
    public IReadOnlyList<InputButton> Modifiers => [.. _modifiersOf.Values.SelectMany(set => set).Distinct()];

    /// <summary>
    /// The pause action must keep a chord: without it a player could no longer reach the menus that rebind it.
    /// </summary>
    public static bool IsRequired(Actions action) => action == Actions.Close;

    /// <summary>Replaces an action's chords; false when the action would lose its last chord but needs one.</summary>
    public bool Set(Actions action, params IReadOnlyList<KeyChord> chords)
    {
        if (chords.Count == 0 && IsRequired(action)) return false;
        _chords[action] = [.. chords.Distinct()];
        Changed();
        return true;
    }

    public bool Add(Actions action, KeyChord chord) => Set(action, [.. For(action), chord]);

    public bool Remove(Actions action, KeyChord chord) => Set(action, [.. For(action).Where(c => c != chord)]);

    /// <summary>The current bindings, to put back with <see cref="Restore"/>.</summary>
    public IReadOnlyDictionary<Actions, IReadOnlyList<KeyChord>> Snapshot() => new Dictionary<Actions, IReadOnlyList<KeyChord>>(_chords);

    public void Restore(IReadOnlyDictionary<Actions, IReadOnlyList<KeyChord>> snapshot)
    {
        _chords.Clear();
        foreach (var (action, chords) in snapshot) _chords[action] = chords;
        Changed();
    }

    public void ResetToDefaults()
    {
        _chords.Clear();
        foreach (var info in ActionCatalog.All) _chords[info.Action] = Defaults(info);
        Changed();
    }

    public void Reset(Actions action) => Set(action, Defaults(ActionCatalog.For(action)));

    public bool IsDefault(Actions action) => For(action).SequenceEqual(Defaults(ActionCatalog.For(action)));

    private static IReadOnlyList<KeyChord> Defaults(ActionInfo info) =>
        info.Key is { } key ? [key] : info.Mouse is { } button ? [button] : [];

    /// <summary>
    /// Applies settings.json "KeyBindings": action name to chords separated by commas ("H", "MouseRight",
    /// "AltLeft+F, G"); an empty text leaves the action without a key. Unreadable entries are reported and skipped.
    /// Returns how many actions were set.
    /// </summary>
    public int Apply(IReadOnlyDictionary<string, string> stored)
    {
        int applied = 0;
        foreach (var (actionName, text) in stored)
        {
            if (ActionCatalog.Find(actionName) is not { Action: var action })
            {
                if (actionName.Contains(':'))
                {
                    _ofMissingMods[actionName] = text;
                    continue;
                }
                Console.Error.WriteLine($"[Input] Unknown action '{actionName}' in KeyBindings.");
                continue;
            }
            var chords = new List<KeyChord>();
            bool unreadable = false;
            foreach (string part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (KeyChord.TryParse(part, out var chord)) chords.Add(chord);
                else
                {
                    unreadable = true;
                    Console.Error.WriteLine($"[Input] Unknown key '{part}' for {actionName} in KeyBindings.");
                }
            }
            // A typo must not take the action's only key away.
            if (chords.Count == 0 && unreadable) continue;
            if (Set(action, chords)) applied++;
        }
        return applied;
    }

    /// <summary>The bindings that differ from the defaults, as <see cref="Apply"/> reads them.</summary>
    public Dictionary<string, string> ToSettings() =>
        ActionCatalog.All.Where(info => !IsDefault(info.Action))
            .Select(info => KeyValuePair.Create(info.Id, string.Join(", ", For(info.Action).Select(chord => chord.Id))))
            .Concat(_ofMissingMods).ToDictionary();

    // Chosen for mods that are not loaded now, so that they are still there when the mod comes back.
    private readonly Dictionary<string, string> _ofMissingMods = [];

    /// <summary>Starts again from the defaults and <paramref name="stored"/>, after the mods and with them the actions changed.</summary>
    public void Reload(IReadOnlyDictionary<string, string> stored)
    {
        _ofMissingMods.Clear();
        ResetToDefaults();
        Apply(stored);
    }

    /// <summary>Whether a chord of the action is held right now.</summary>
    public bool IsHeld(Actions action, Func<InputButton, bool> isDown)
    {
        var chords = For(action);
        for (int i = 0; i < chords.Count; i++)
            if (isDown(chords[i].Button) && ModifierMatches(chords[i], isDown)) return true;
        return false;
    }

    /// <summary>The actions that pressing <paramref name="button"/> triggers.</summary>
    public IReadOnlyList<Actions> TriggeredBy(InputButton button, Func<InputButton, bool> isDown) =>
        [.. _chords.Where(entry => entry.Value.Any(chord => chord.Button == button && ModifierMatches(chord, isDown))).Select(entry => entry.Key)];

    /// <summary>
    /// A combination needs its modifier held. A plain button works whatever else is held (sprinting with Ctrl must not
    /// stop W), except while a modifier is down that makes a combination with this very button.
    /// </summary>
    private bool ModifierMatches(KeyChord chord, Func<InputButton, bool> isDown)
    {
        if (chord.Modifier is { } modifier) return isDown(modifier);
        if (!_modifiersOf.TryGetValue(chord.Button, out var modifiers)) return true;
        foreach (var other in modifiers)
            if (isDown(other)) return false;
        return true;
    }

    private void Changed()
    {
        _modifiersOf.Clear();
        foreach (var chord in _chords.Values.SelectMany(chords => chords))
        {
            if (chord.Modifier is not { } modifier) continue;
            if (!_modifiersOf.TryGetValue(chord.Button, out var modifiers)) _modifiersOf[chord.Button] = modifiers = [];
            modifiers.Add(modifier);
        }
        Version++;
    }
}
