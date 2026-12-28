using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.UI.Pages;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>All settings in tabs, for the start menu and the paused game. A new group of settings is a new <see cref="ISettingsTab"/>.</summary>
internal sealed class SettingsPage : IUiPage
{
    private readonly ISettingsTab[] _tabs;
    private int _shown;

    private SettingsPage(params ISettingsTab[] tabs) => _tabs = tabs;

    /// <param name="modsChanged">Settings of mods were changed: read the mods again.</param>
    public static SettingsPage ForMenu(GameSettings settings, Func<string?> clipboard, Action modsChanged) => new(
        new GraphicsTab(settings), new SoundTab(settings), new PlayerTab(settings), new WorldTab(settings, WorldTab.Place.Menu),
        new NewWorldTab(settings, clipboard), new ModsTab(inGame: false, modsChanged));

    /// <param name="ownWorld">False on a server, whose rules are not this player's choice.</param>
    /// <param name="modsChanged">Settings of mods were changed; the running world goes on with the old ones.</param>
    public static SettingsPage ForGame(GameSettings settings, bool ownWorld, Action modsChanged) => new(
        new GraphicsTab(settings), new SoundTab(settings), new PlayerTab(settings), new WorldTab(settings, ownWorld ? WorldTab.Place.OwnWorld : WorldTab.Place.Server),
        new ModsTab(inGame: true, modsChanged));

    public void Draw(Ui ui, Action close)
    {
        ui.Horizontal(row =>
        {
            row.Heading(T("settings.title"));
            if (row.Button(T("controls.back")).Clicked) close();
        });
        ui.HorizontalWrapped(row =>
        {
            for (int i = 0; i < _tabs.Length; i++)
                if (UiTheme.Choice(row, _tabs[i].Title, i == _shown)) _shown = i;
        });
        ui.Separator();
        ScrollArea.Vertical.AutoShrink((false, false)).IdSalt($"settings-{_shown}").Show(ui, _tabs[_shown].Draw);
    }

    public void Closed()
    {
        foreach (var tab in _tabs) tab.Closed();
    }
}
