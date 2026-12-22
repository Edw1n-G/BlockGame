using Silk.NET.Input;

namespace EdwinCraft.Input;

/// <summary>
/// The state and commands of the controls page, without any drawing: which key and which combination layer is chosen,
/// waiting for a key press, and changing bindings with undo.
/// </summary>
public sealed class BindingEditor(KeyBindings bindings)
{
    /// <summary>Held keys that always have a page, even before the first combination uses them.</summary>
    private static readonly InputButton[] DefaultLayers = [Key.AltLeft, Key.ControlLeft, Key.ShiftLeft];

    private readonly List<InputButton> _addedLayers = [];
    private readonly Stack<IReadOnlyDictionary<Actions, IReadOnlyList<KeyChord>>> _undo = new();

    public KeyBindings Bindings => bindings;
    public KeyUsageMap Usage { get; } = new(bindings);

    /// <summary>The held key whose combinations are shown and edited; null for keys pressed alone.</summary>
    public InputButton? Layer { get; private set; }

    public IReadOnlyList<InputButton> Layers => [.. DefaultLayers.Concat(bindings.Modifiers).Concat(_addedLayers).Distinct()];

    /// <summary>The chosen key on the picture.</summary>
    public InputButton? Selected { get; private set; }

    public KeyChord? SelectedChord => Selected is { } button ? new KeyChord(button, Layer) : null;

    /// <summary>The action waiting for its new key.</summary>
    public Actions? WaitingAction { get; private set; }

    /// <summary>Whether the next key becomes a new combination layer.</summary>
    public bool WaitingForLayer { get; private set; }

    public bool IsWaiting => WaitingForLayer || WaitingAction != null;

    /// <summary>New keys are added to an action's keys instead of replacing them.</summary>
    public bool KeepExisting { get; set; }

    public bool CanUndo => _undo.Count > 0;

    public void ShowLayer(InputButton? layer)
    {
        Layer = layer;
        if (Selected == layer) Selected = null;
        CancelWaiting();
    }

    /// <summary>Shows a chord on the picture, switching to its layer.</summary>
    public void Show(KeyChord chord)
    {
        ShowLayer(chord.Modifier);
        Selected = chord.Button;
    }

    public void WaitForKey(Actions action)
    {
        CancelWaiting();
        WaitingAction = action;
    }

    public void WaitForLayer()
    {
        CancelWaiting();
        WaitingForLayer = true;
    }

    /// <summary>Stops waiting for a key; false when nothing was waiting.</summary>
    public bool CancelWaiting()
    {
        bool waiting = IsWaiting;
        WaitingAction = null;
        WaitingForLayer = false;
        return waiting;
    }

    /// <summary>A key was clicked on the picture or pressed on the device: finishes what was waiting, or selects it.</summary>
    public void Choose(InputButton button)
    {
        if (WaitingForLayer)
        {
            if (!Layers.Contains(button)) _addedLayers.Add(button);
            ShowLayer(button);
            return;
        }
        // The held key itself cannot be the second key of its combinations.
        if (button == Layer) return;
        Selected = button;
        if (WaitingAction is not { } action) return;
        CancelWaiting();
        Assign(action);
    }

    /// <summary>Puts an action on the selected key.</summary>
    public void Assign(Actions action)
    {
        if (SelectedChord is not { } chord || bindings.For(action).Contains(chord)) return;
        Edit(() => KeepExisting ? bindings.Add(action, chord) : bindings.Set(action, chord));
    }

    public void Remove(Actions action, KeyChord chord) => Edit(() => bindings.Remove(action, chord));

    /// <summary>Whether the action may lose this chord (the pause action keeps its last one).</summary>
    public bool CanRemove(Actions action) => !KeyBindings.IsRequired(action) || bindings.For(action).Count > 1;

    public void Reset(Actions action) => Edit(() => { bindings.Reset(action); return true; });

    public void ResetAll() => Edit(() => { bindings.ResetToDefaults(); return true; });

    public void Undo()
    {
        if (_undo.TryPop(out var snapshot)) bindings.Restore(snapshot);
    }

    private void Edit(Func<bool> change)
    {
        var before = bindings.Snapshot();
        if (change()) _undo.Push(before);
    }
}
