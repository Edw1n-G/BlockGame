using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>Left panel: start a new world on an unused seed, continue one of the last played ones, or open the page with all of them.</summary>
/// <param name="play">Starts the world of the current settings.</param>
internal sealed class WorldsPanel(GameSettings settings, WorldLibrary library, Action play, Action openPage) : IUiElement
{
    // Rescanned every 2 s (the folder scan touches every world directory).
    private IReadOnlyList<WorldEntry> _worlds = [];
    private DateTime _worldsScanned = DateTime.MinValue;
    /// <summary>How many saved worlds the menu lists.</summary>
    private const int ListedWorlds = 6;

    public void Draw(Context ctx)
    {
        if (DateTime.UtcNow - _worldsScanned > TimeSpan.FromSeconds(2))
        {
            try { _worlds = library.List(settings.Worldtype); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _worlds = []; }
            _worldsScanned = DateTime.UtcNow;
        }

        new Area("WorldsArea")
            .Anchor(Align2.LeftCenter, new EVec2(30, 0))
            .Show(ctx, ui => new Frame
                {
                    Fill = Color32.FromBlackAlpha(170), InnerMargin = Margin.Same(12),
                    CornerRadius = new CornerRadius { Nw = 8, Ne = 8, Sw = 8, Se = 8 }
                }
                .Show(ui, panel =>
                {
                    panel.Heading(T("menu.worlds"));
                    panel.Label(T("menu.worlds.chosen", settings.Seed));
                    if (panel.Button(T("menu.worlds.new")).Clicked && library.FreeSeed(settings.Worldtype) is { } fresh)
                    {
                        settings.Seed = fresh;
                        // Not those of the world played last; the page with all worlds offers a choice.
                        (settings.CanFly, settings.Difficulty) = (true, Difficulty.Normal);
                        play();
                        return;
                    }
                    if (panel.Button(T("menu.worlds.all", _worlds.Count)).Clicked) openPage();
                    panel.Separator();
                    if (_worlds.Count == 0) panel.Label(T("menu.worlds.none"));
                    foreach (var world in _worlds.Take(ListedWorlds))
                        panel.Horizontal(row =>
                        {
                            if (row.Button(T("menu.worlds.play")).Clicked)
                            {
                                WorldsPage.Choose(settings, world);
                                play();
                            }
                            row.Label(WorldsPage.NameOf(world)).OnHoverText(T("menu.worlds.entry", world.Seed, world.LastPlayedUtc.ToLocalTime()));
                        });
                }));
    }
}
