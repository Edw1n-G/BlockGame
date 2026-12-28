using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Controls;

/// <summary>
/// The actions to choose from, all or only those without a key: each with its keys and a button that puts it on the
/// selected key, or waits for a key press while none is selected.
/// </summary>
internal sealed class ActionList(BindingEditor editor)
{
    /// <summary>Room for the longest action name and three or four keys behind it.</summary>
    private const float MinColumnWidth = 520;
    private const int MaxColumns = 3;

    private ActionFilter _filter = ActionFilter.All;
    private string _search = "";

    /// <summary>The action under the pointer.</summary>
    public Actions? Hovered { get; private set; }

    public void Draw(Ui ui)
    {
        ui.HorizontalWrapped(row =>
        {
            Filter(row, ActionFilter.All, T("controls.filter.all"));
            Filter(row, ActionFilter.Unbound, T("controls.filter.unbound"));
            Filter(row, ActionFilter.Conflicts, T("controls.filter.conflicts"));
            Filter(row, ActionFilter.SeveralKeys, T("controls.filter.several"));
            row.Add(Egui.Widgets.TextEdit.Singleline(ref _search).HintText(T("controls.search")).DesiredWidth(150));
        });
        bool keep = editor.KeepExisting;
        if (ui.Checkbox(ref keep, T("controls.keep_existing")).Changed) editor.KeepExisting = keep;
        ui.Separator();

        Hovered = null;
        string search = _search.Trim();
        var shown = ActionCatalog.All.Where(info => editor.Bindings.Matches(_filter, info.Action) && editor.Bindings.Contains(info, search)).ToList();
        Egui.Containers.ScrollArea.Vertical.AutoShrink((false, false)).Show(ui, list =>
        {
            if (shown.Count == 0) list.ColoredLabel(UiTheme.WeakText, T("controls.filter.empty"));
            // Categories fill as many columns as fit, each going to the shortest one so far.
            int columns = Math.Clamp((int)(list.AvailableWidth / MinColumnWidth), 1, MaxColumns);
            var rows = new int[columns];
            var categories = shown.GroupBy(info => info.Category).Select(category =>
            {
                int column = Array.IndexOf(rows, rows.Min());
                rows[column] += category.Count() + 1;
                return (Column: column, Actions: category);
            }).ToList();
            list.Columns((nuint)columns, uis =>
            {
                foreach (var (column, category) in categories) DrawCategory(uis[column], category);
            });
        });
    }

    private void DrawCategory(Ui ui, IGrouping<ActionCategory, ActionInfo> category)
    {
        ui.ColoredLabel(UiTheme.Accent, CategoryName(category.Key));
        new Egui.Grid("actions-" + category.Key).Striped(true).Show(ui, grid =>
        {
            foreach (var info in category) DrawRow(grid, info);
        });
        ui.AddSpace(6);
    }

    private void Filter(Ui row, ActionFilter filter, string name)
    {
        int count = ActionCatalog.All.Count(info => editor.Bindings.Matches(filter, info.Action));
        if (UiTheme.Choice(row, T("controls.count", name, count), _filter == filter)) _filter = filter;
    }

    private void DrawRow(Ui grid, ActionInfo info)
    {
        var chords = editor.Bindings.For(info.Action);
        DrawAssignButton(grid, info.Action, chords);
        if (grid.Label(ActionCatalog.NameOf(info)).Hovered) Hovered = info.Action;
        grid.Horizontal(keys =>
        {
            if (chords.Count == 0) keys.ColoredLabel(UiTheme.WeakText, T("controls.no_key"));
            foreach (var chord in chords)
            {
                var color = editor.Bindings.IsShared(chord) ? UiTheme.Bad : UiTheme.Text;
                var key = keys.Button(new RichText(KeyNames.Name(chord)).Color(color));
                if (key.Hovered) Hovered = info.Action;
                if (key.Clicked) editor.Show(chord);
            }
            if (chords.Count > 1) keys.ColoredLabel(UiTheme.Info, T("controls.key_count", chords.Count)).OnHoverText(T("controls.legend.several"));
            if (!editor.Bindings.IsDefault(info.Action) && keys.SmallButton(T("controls.reset")).OnHoverText(T("controls.reset.hint")).Clicked)
                editor.Reset(info.Action);
        });
        grid.EndRow();
    }

    private void DrawAssignButton(Ui grid, Actions action, IReadOnlyList<KeyChord> chords)
    {
        if (editor.WaitingAction == action)
        {
            if (UiTheme.Choice(grid, T("controls.waiting"), true)) editor.CancelWaiting();
        }
        else if (editor.SelectedChord is { } selected)
            grid.AddEnabledUi(!chords.Contains(selected), enabled =>
            {
                if (enabled.Button(T("controls.assign")).Clicked) editor.Assign(action);
            });
        else if (grid.Button(T("controls.press")).Clicked) editor.WaitForKey(action);
    }

    private static string CategoryName(ActionCategory category) => category switch
    {
        ActionCategory.Movement => T("controls.category.movement"),
        ActionCategory.Blocks => T("controls.category.blocks"),
        ActionCategory.View => T("controls.category.view"),
        ActionCategory.Window => T("controls.category.window"),
        ActionCategory.Mods => T("controls.category.mods"),
        _ => T("controls.category.development"),
    };
}
