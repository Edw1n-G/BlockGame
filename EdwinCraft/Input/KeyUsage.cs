namespace EdwinCraft.Input;

public enum KeyUse
{
    Free,
    /// <summary>One action.</summary>
    Bound,
    /// <summary>Several actions on the same key.</summary>
    Shared,
    /// <summary>The held key of the combinations being shown; it cannot carry one of them itself.</summary>
    Held,
}

/// <param name="HasOtherKeys">One of the actions can also be reached with another key.</param>
/// <param name="IsModifier">The key is held for combinations elsewhere.</param>
public readonly record struct KeyUsage(KeyUse Use, IReadOnlyList<Actions> Actions, bool HasOtherKeys, bool IsModifier);

/// <summary>What every key does alone, or together with one held key. Rebuilt only when the bindings change.</summary>
public sealed class KeyUsageMap(KeyBindings bindings)
{
    private readonly Dictionary<InputButton, List<Actions>> _actions = new();
    private HashSet<InputButton> _modifiers = [];
    private int _version = -1;
    private InputButton? _layer;

    /// <param name="layer">The held key of the combinations to look at; null for keys pressed alone.</param>
    public KeyUsage Of(InputButton button, InputButton? layer)
    {
        Refresh(layer);
        IReadOnlyList<Actions> actions = _actions.TryGetValue(button, out var found) ? found : [];
        var use = button == layer ? KeyUse.Held : actions.Count switch { 0 => KeyUse.Free, 1 => KeyUse.Bound, _ => KeyUse.Shared };
        return new KeyUsage(use, actions, actions.Any(action => bindings.For(action).Count > 1), _modifiers.Contains(button));
    }

    /// <summary>All buttons with an action in this layer.</summary>
    public IReadOnlyCollection<InputButton> BoundButtons(InputButton? layer)
    {
        Refresh(layer);
        return _actions.Keys;
    }

    private void Refresh(InputButton? layer)
    {
        if (_version == bindings.Version && _layer == layer) return;
        _version = bindings.Version;
        _layer = layer;
        _modifiers = [.. bindings.Modifiers];
        _actions.Clear();
        foreach (var info in ActionCatalog.All)
            foreach (var chord in bindings.For(info.Action))
            {
                if (chord.Modifier != layer) continue;
                if (!_actions.TryGetValue(chord.Button, out var actions)) _actions[chord.Button] = actions = [];
                actions.Add(info.Action);
            }
    }
}
