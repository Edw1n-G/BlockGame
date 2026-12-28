using EdwinCraft.Core.Settings;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

internal sealed class SoundTab(GameSettings settings) : ISettingsTab
{
    public string Title => T("settings.tab.sound");

    public void Draw(Ui ui) => SettingRows.Show(ui, "settings-sound", rows =>
    {
        rows.Slider(T("settings.volume"), (int)MathF.Round(settings.SoundVolume * 100), 0, 100, percent => settings.SetSoundVolume(percent / 100f));
        rows.Toggle(T("settings.sound"), settings.Sound, on => settings.Sound = on);
        rows.Toggle(T("settings.music"), settings.Music, on => settings.Music = on);
    });
}
