using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>Left panel: start a new world on an unused seed, or continue one of the saved worlds.</summary>
/// <param name="play">Starts the world of the current settings.</param>
internal sealed class WorldsPanel(GameSettings settings, Action play) : IUiElement
{
    // Saved worlds of the current world graph, rescanned every 2 s (the folder scan touches every world directory).
    private IReadOnlyList<ChunkStore.SavedWorld> _worlds = [];
    private DateTime _worldsScanned = DateTime.MinValue;
    private string? _worldsWorldtype;
    /// <summary>How many saved worlds the menu lists.</summary>
    private const int ListedWorlds = 6;

    public void Draw(Context ctx)
    {
        string root = settings.SaveDirectory ?? GameSettings.DefaultSaveDirectory;
        if (DateTime.UtcNow - _worldsScanned > TimeSpan.FromSeconds(2) || _worldsWorldtype != settings.Worldtype)
        {
            try { _worlds = ChunkStore.ListWorlds(root, settings.Worldtype); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _worlds = []; }
            _worldsScanned = DateTime.UtcNow;
            _worldsWorldtype = settings.Worldtype;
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
                    if (panel.Button(T("menu.worlds.new")).Clicked &&
                        ChunkStore.FreeSeed(root, settings.Worldtype, Random.Shared.Next(1, 1001), 1000) is { } fresh)
                    {
                        settings.Seed = fresh;
                        play();
                        return;
                    }
                    panel.Separator();
                    if (_worlds.Count == 0) panel.Label(T("menu.worlds.none"));
                    foreach (var world in _worlds.Take(ListedWorlds))
                    {
                        panel.Horizontal(row =>
                        {
                            if (row.Button(T("menu.worlds.play")).Clicked)
                            {
                                settings.Seed = world.Seed;
                                        play();
                            }
                            row.Label(T("menu.worlds.entry", world.Seed, world.LastSavedUtc.ToLocalTime()));
                        });
                    }
                    if (_worlds.Count > ListedWorlds) panel.Label(T("menu.worlds.more", _worlds.Count - ListedWorlds));
                }));
    }
}
