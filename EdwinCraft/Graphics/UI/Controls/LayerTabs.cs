using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Controls;

/// <summary>One tab for keys pressed alone and one per held key ("Alt + …"), plus a free choice of another held key.</summary>
internal sealed class LayerTabs(BindingEditor editor)
{
    public void Draw(Ui ui) => ui.HorizontalWrapped(row =>
    {
        Tab(row, null, T("controls.layer.none"));
        foreach (var layer in editor.Layers) Tab(row, layer, T("controls.layer.with", KeyNames.Name(layer)));
        if (UiTheme.Choice(row, T("controls.layer.other"), editor.WaitingForLayer))
        {
            if (editor.WaitingForLayer) editor.CancelWaiting();
            else editor.WaitForLayer();
        }
    });

    private void Tab(Ui row, InputButton? layer, string name)
    {
        int count = ActionCatalog.All.Count(info => editor.Bindings.For(info.Action).Any(chord => chord.Modifier == layer));
        if (UiTheme.Choice(row, count > 0 ? T("controls.count", name, count) : name, !editor.WaitingForLayer && editor.Layer == layer))
            editor.ShowLayer(layer);
    }
}
