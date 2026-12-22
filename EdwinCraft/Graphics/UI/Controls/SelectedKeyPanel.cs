using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Controls;

/// <summary>The selected key: what it does, with a button to take each action off it.</summary>
internal sealed class SelectedKeyPanel(BindingEditor editor)
{
    public void Draw(Ui ui)
    {
        if (editor.SelectedChord is not { } chord)
        {
            ui.Heading(T("controls.selected.none"));
            ui.ColoredLabel(UiTheme.WeakText, T("controls.selected.hint"));
            return;
        }
        ui.Heading(KeyNames.Name(chord));
        var usage = editor.Usage.Of(chord.Button, editor.Layer);
        if (usage.Use == KeyUse.Free) ui.ColoredLabel(UiTheme.WeakText, T("controls.key.free"));
        if (usage.Use == KeyUse.Shared) ui.ColoredLabel(UiTheme.Bad, T("controls.key.shared", usage.Actions.Count));
        if (usage.IsModifier) ui.ColoredLabel(UiTheme.Info, T("controls.key.modifier"));
        foreach (var action in usage.Actions) DrawAction(ui, action, chord);
        ui.Separator();
        ui.ColoredLabel(UiTheme.WeakText, T("controls.selected.assign"));
    }

    private void DrawAction(Ui ui, Actions action, KeyChord chord)
    {
        ui.HorizontalWrapped(row =>
        {
            row.AddEnabledUi(editor.CanRemove(action), enabled =>
            {
                var button = enabled.SmallButton(T("controls.remove"));
                button.OnDisabledHoverText(T("controls.remove.required"));
                if (button.Clicked) editor.Remove(action, chord);
            });
            row.Label(ActionCatalog.NameOf(ActionCatalog.For(action)));
        });
        var others = editor.Bindings.For(action).Where(other => other != chord).ToList();
        if (others.Count > 0) ui.ColoredLabel(UiTheme.Info, T("controls.also_on", KeyNames.List(others)));
    }
}
