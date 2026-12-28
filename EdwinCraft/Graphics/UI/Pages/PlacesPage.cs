using System.Numerics;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using Egui.Containers;
using Key = Silk.NET.Input.Key;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The places of this world: name the spot the player stands on, choose one to be shown the way, delete one.</summary>
/// <param name="feet">Where the player stands.</param>
/// <param name="travel">Takes the player to a place at once; null where that is not allowed.</param>
/// <param name="closed">Called once the page is closed.</param>
internal sealed class PlacesPage(Places places, Vector3 feet, KeyBindings bindings, Action<Place>? travel, Action? closed = null) : IUiPage
{
    private string _name = "";
    private bool _typing, _entered, _toggled;
    private Place? _deleting;

    public void Draw(Ui ui, Action close)
    {
        if (_toggled) close();
        ui.Horizontal(row =>
        {
            row.Heading(T("places.title"));
            if (row.Button(T("controls.back")).Clicked) close();
        });
        ui.Separator();
        ui.Horizontal(row =>
        {
            row.Label(T("places.name"));
            row.Add(Egui.Widgets.TextEdit.Singleline(ref _name).HintText(DefaultName));
            if (row.Button(T("places.add")).Clicked || _entered) Add();
        });
        _entered = false;
        _typing = ui.Ctx.TextEditFocused;
        if (places.Own.Count >= Places.MaxOwn) ui.ColoredLabel(UiTheme.WeakText, T("places.full", Places.MaxOwn));
        ui.Separator();
        var all = places.All.ToList();
        if (all.Count == 0) ui.ColoredLabel(UiTheme.WeakText, T("places.none"));
        ScrollArea.Vertical.AutoShrink((false, false)).Show(ui, list =>
        {
            foreach (var place in all) DrawPlace(list, place);
        });
    }

    private string DefaultName => T("places.default_name", places.Own.Count + 1);

    private void Add()
    {
        string name = _name.Trim().Length == 0 ? DefaultName : _name;
        if (places.Add(name, (int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Y), (int)MathF.Floor(feet.Z)) != null) _name = "";
    }

    private void DrawPlace(Ui list, Place place) => list.Horizontal(row =>
    {
        bool isTarget = places.Target == place;
        if (UiTheme.Choice(row, T("places.head"), isTarget)) places.Head(isTarget ? null : place);
        if (travel != null && row.Button(T("places.travel")).Clicked) travel(place);
        if (place.Kind == PlaceKind.Own) DrawDelete(row, place);
        row.ColoredLabel(isTarget ? UiTheme.Accent : UiTheme.Text, PlaceTexts.NameOf(place));
        row.ColoredLabel(UiTheme.WeakText, PlaceTexts.Describe(PlaceTexts.WayTo(place, feet)));
        row.ColoredLabel(UiTheme.WeakText, $"({place.X}, {place.Y}, {place.Z})");
    });

    private void DrawDelete(Ui row, Place place)
    {
        if (_deleting != place)
        {
            if (row.Button(T("places.delete")).Clicked) _deleting = place;
            return;
        }
        if (row.Button(T("places.delete.confirm")).Clicked)
        {
            places.Remove(place);
            _deleting = null;
        }
        if (row.Button(T("places.cancel")).Clicked) _deleting = null;
    }

    /// <summary>The key that opened the page closes it, too, unless it is a letter of a name.</summary>
    public void Pressed(InputButton button)
    {
        if (_typing) _entered |= button == Key.Enter || button == Key.KeypadEnter;
        else _toggled |= bindings.For(Actions.TogglePlaces).Any(chord => chord.Button == button);
    }

    /// <summary>Escape first gives up deleting.</summary>
    public bool Back()
    {
        if (_deleting == null) return false;
        _deleting = null;
        return true;
    }

    public void Closed() => closed?.Invoke();
}
