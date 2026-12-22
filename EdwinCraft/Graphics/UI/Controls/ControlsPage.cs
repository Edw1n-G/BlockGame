using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;
using Egui;
using Silk.NET.Input;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Controls;

/// <summary>
/// The page for keyboard and mouse bindings. It only arranges its parts; what they do is in
/// <see cref="BindingEditor"/>, which they share.
/// </summary>
public sealed class ControlsPage : IUiPage
{
    private const float KeyPanelWidth = 230;

    private readonly GameSettings _settings;
    private readonly string _settingsPath;
    private readonly BindingEditor _editor;
    private readonly LayerTabs _tabs;
    private readonly DevicePicture _picture;
    private readonly SelectedKeyPanel _keyPanel;
    private readonly ActionList _actions;
    private bool _typing;

    public ControlsPage(KeyBindings bindings, GameSettings settings, string? settingsPath = null)
    {
        _settings = settings;
        _settingsPath = settingsPath ?? UserSettings.DefaultPath;
        _editor = new BindingEditor(bindings);
        _tabs = new LayerTabs(_editor);
        _picture = new DevicePicture(_editor, settings);
        _keyPanel = new SelectedKeyPanel(_editor);
        _actions = new ActionList(_editor);
    }

    public void Draw(Ui ui, Action close)
    {
        _typing = ui.Ctx.TextEditFocused;
        float pageHeight = ui.AvailableHeight;
        DrawHeader(ui, close);
        _tabs.Draw(ui);
        DrawPrompt(ui);
        _picture.Draw(ui, pageHeight, _actions.Hovered);
        ui.AddSpace(4);
        DrawPanels(ui);
    }

    /// <summary>Any key selects itself on the picture, except while the search field gets it.</summary>
    public void Pressed(InputButton button)
    {
        // The left button works the page itself; it is chosen on the picture instead.
        if (button == MouseButton.Left || _typing && !_editor.IsWaiting) return;
        _editor.Choose(button);
    }

    // While typing, Escape only leaves the search field (Egui does that itself).
    public bool Back() => _editor.CancelWaiting() || _typing;

    public void Closed()
    {
        _settings.KeyBindings = _editor.Bindings.ToSettings();
        // Written now as well as on exit, so a crash does not lose the new keys.
        UserSettings.TrySaveControls(_settings, _settingsPath);
    }

    private void DrawHeader(Ui ui, Action close) => ui.HorizontalWrapped(row =>
    {
        if (row.Button(T("controls.back")).Clicked) close();
        row.Heading(T("controls.title"));
        row.Separator();
        Format(row, KeyboardFormat.Full, "100 %");
        Format(row, KeyboardFormat.Tenkeyless, "80 %");
        Format(row, KeyboardFormat.Sixty, "60 %");
        row.Separator();
        if (UiTheme.Choice(row, "ISO", _settings.KeyboardIso)) _settings.KeyboardIso = true;
        if (UiTheme.Choice(row, "ANSI", !_settings.KeyboardIso)) _settings.KeyboardIso = false;
        row.Separator();
        row.AddEnabledUi(_editor.CanUndo, undo =>
        {
            if (undo.Button(T("controls.undo")).Clicked) _editor.Undo();
        });
        if (row.Button(T("controls.reset_all")).Clicked) _editor.ResetAll();
    });

    private void Format(Ui row, KeyboardFormat format, string name)
    {
        if (UiTheme.Choice(row, name, _settings.KeyboardFormat == format)) _settings.KeyboardFormat = format;
    }

    /// <summary>One line that says what a click or key press does now; always there, so the picture does not jump.</summary>
    private void DrawPrompt(Ui ui)
    {
        if (_editor.WaitingForLayer) ui.ColoredLabel(UiTheme.Accent, T("controls.prompt.layer"));
        else if (_editor.WaitingAction is { } action)
            ui.ColoredLabel(UiTheme.Accent, T("controls.prompt.action", ActionCatalog.NameOf(ActionCatalog.For(action))));
        else if (_editor.Layer is { } layer) ui.ColoredLabel(UiTheme.WeakText, T("controls.prompt.combination", KeyNames.Name(layer)));
        else ui.ColoredLabel(UiTheme.WeakText, T("controls.prompt.key"));
    }

    private void DrawPanels(Ui ui)
    {
        float height = Math.Max(80, ui.AvailableHeight), width = ui.AvailableWidth;
        ui.HorizontalTop(row =>
        {
            Panel(row, KeyPanelWidth, height, _keyPanel.Draw);
            Panel(row, width - KeyPanelWidth - row.Spacing.ItemSpacing.X, height, _actions.Draw);
        });
    }

    private static void Panel(Ui row, float width, float height, Action<Ui> content)
    {
        const float margin = 10;
        row.AllocateUiWithLayout(new EVec2(width, height), Layout.TopDown(Align.Min), area => UiTheme.Panel(margin).Show(area, panel =>
        {
            panel.SetWidth(width - 2 * margin - 2);
            panel.SetHeight(height - 2 * margin - 2);
            content(panel);
        }));
    }
}
