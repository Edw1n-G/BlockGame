using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>
/// Settings one below the other: the name on the left, what changes it on the right. Every tab of the settings page
/// draws its rows with this, so that they all look alike. A row's hint appears under the mouse.
/// </summary>
internal readonly ref struct SettingRows
{
    private const float NameWidth = 250, SliderWidth = 220;
    private readonly Ui _grid;

    private SettingRows(Ui grid) => _grid = grid;

    /// <param name="id">Different for each block of rows on a page.</param>
    public static void Show(Ui ui, string id, Action<SettingRows> rows) =>
        new Grid(new Id(id)).MinColWidth(NameWidth).Spacing(new EVec2(16, 8)).Show(ui, grid =>
        {
            var style = grid.Style;
            style.Spacing.SliderWidth = SliderWidth;
            grid.SetStyle(style);
            rows(new SettingRows(grid));
        });

    public void Toggle(string name, bool value, Action<bool> set, string? hint = null)
    {
        Name(name, hint);
        if (_grid.Checkbox(ref value, value ? T("settings.on") : T("settings.off")).Changed) set(value);
        _grid.EndRow();
    }

    public void Slider(string name, int value, int min, int max, Action<int> set, string? hint = null)
    {
        Name(name, hint);
        if (_grid.Add(new Egui.Widgets.Slider<int>(ref value, min, max)).Changed) set(value);
        _grid.EndRow();
    }

    /// <param name="step">Smallest difference between two values; 0 for any.</param>
    public void Slider(string name, double value, double min, double max, double step, Action<double> set, string? hint = null)
    {
        Name(name, hint);
        var slider = new Egui.Widgets.Slider<double>(ref value, min, max);
        if (_grid.Add(step > 0 ? slider.StepBy(step) : slider).Changed) set(value);
        _grid.EndRow();
    }

    /// <summary>Few choices, all in sight.</summary>
    public void Choice<TValue>(string name, IEnumerable<(TValue Value, string Text)> choices, TValue chosen, Action<TValue> set, string? hint = null)
    {
        Name(name, hint);
        _grid.Horizontal(row =>
        {
            foreach (var (value, text) in choices)
                if (UiTheme.Choice(row, text, EqualityComparer<TValue>.Default.Equals(value, chosen))) set(value);
        });
        _grid.EndRow();
    }

    /// <summary>Anything else on the right side.</summary>
    public void Custom(string name, Action<Ui> draw, string? hint = null)
    {
        Name(name, hint);
        _grid.Horizontal(draw);
        _grid.EndRow();
    }

    private void Name(string name, string? hint)
    {
        var label = _grid.Label(name);
        if (!string.IsNullOrEmpty(hint)) label.OnHoverText(hint);
    }
}
