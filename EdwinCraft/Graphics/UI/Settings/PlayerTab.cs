using EdwinCraft.Core.Settings;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>Language and mouse. The keys have a page of their own (<see cref="Controls.ControlsPage"/>).</summary>
internal sealed class PlayerTab(GameSettings settings) : ISettingsTab
{
    private readonly IReadOnlyList<(string Language, string Name)> _languages = Languages();

    public string Title => T("settings.tab.player");

    public void Draw(Ui ui) => SettingRows.Show(ui, "settings-player", rows =>
    {
        rows.Custom(T("settings.language"), DrawLanguages);
        rows.Slider(T("settings.mouse_sensitivity"), settings.MouseSensitivity, 0.01, 1, 0.01, value => settings.SetMouseSensitivity((float)value));
        rows.Toggle(T("settings.invert_mouse_y"), settings.InvertMouseY, on => settings.InvertMouseY = on);
    });

    /// <summary>All languages in a list; a choice holds at once and is saved with the other settings.</summary>
    private void DrawLanguages(Ui row)
    {
        string current = _languages.FirstOrDefault(l => l.Language == Language).Name ?? Language;
        ComboBox.FromIdSalt(new Id("language")).SelectedText(current).ShowUi(row, list =>
        {
            foreach (var (language, name) in _languages)
            {
                if (!UiTheme.Choice(list, name, language == Language) || language == Language) continue;
                settings.Language = language;
                Load(language);
            }
        });
    }
}
