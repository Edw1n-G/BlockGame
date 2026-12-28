using EdwinCraft.Core.Settings;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>The rules of the running game (<see cref="ISessionRules"/>). On a server they are the server's.</summary>
internal sealed class WorldTab(GameSettings settings, WorldTab.Place place) : ISettingsTab
{
    public enum Place { Menu, OwnWorld, Server }

    public string Title => T("settings.tab.world");

    public void Draw(Ui ui)
    {
        if (place == Place.Server)
        {
            ui.ColoredLabel(UiTheme.WeakText, T("settings.world.server"));
            return;
        }
        SettingRows.Show(ui, "settings-world", rows =>
        {
            rows.Toggle(T("settings.day_night"), settings.DayNight, on => settings.DayNight = on);
            rows.Toggle(T("settings.weather"), settings.Weather, on => settings.Weather = on);
            rows.Toggle(T("settings.npcs"), settings.Npcs, on => settings.Npcs = on);
            // Each world keeps its own, so there is nothing to choose before one is open.
            if (place == Place.OwnWorld)
            {
                rows.Toggle(T("settings.hunger"), settings.Hunger, on => settings.Hunger = on);
                rows.Toggle(T("settings.giants_break_blocks"), settings.GiantsBreakBlocks, on => settings.GiantsBreakBlocks = on);
            }
            rows.Slider(T("settings.player_speed"), settings.PlayerMoveSpeed, 1, 100, 1, speed => settings.SetPlayerMoveSpeed((float)speed));
        });
    }
}
