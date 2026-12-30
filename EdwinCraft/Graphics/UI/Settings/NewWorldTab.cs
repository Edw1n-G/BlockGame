using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>What the next world is made of (<see cref="IWorldSettings"/>). A saved world keeps what it was made with.</summary>
internal sealed class NewWorldTab(GameSettings settings, Func<string?> clipboard) : ISettingsTab
{
    private const int MinSize = 10, MaxSeed = 1000;
    private bool _confirmReset;
    private string? _worldtypeText;
    private string? _worldtypeMessage;

    public string Title => T("settings.tab.new_world");

    public void Draw(Ui ui)
    {
        SettingRows.Show(ui, "settings-new-world", rows =>
        {
            rows.Slider(T("menu.settings.seed"), settings.Seed, 1, MaxSeed, seed =>
            {
                settings.Seed = seed;
                _confirmReset = false;
            });
            rows.Slider(T("menu.settings.world_size"), settings.MapSize, MinSize, GameSettings.MaxMapSize, size =>
            {
                settings.SetMapSize(GameSettings.TileableMapSize(size));
                if (!PlanetStore.Wanted(settings)) SetPlanetMap(false);
            });
            // Planet: crossing the border leads to the opposite side; the terrain blends across it.
            rows.Toggle(T("menu.settings.planet"), settings.WrapWorld, on =>
            {
                settings.WrapWorld = on;
                if (!on) SetPlanetMap(false);
            });
            rows.Toggle(T("menu.settings.planet_map"), PlanetStore.Wanted(settings), SetPlanetMap);
            // Development tool: the world follows the tree selected in a running FastNoise2 Node Editor.
            rows.Toggle(T("menu.settings.node_editor"), settings.NodeEditorLink, on => settings.NodeEditorLink = on);
        });
        ui.Separator();
        DrawWorldGraph(ui);
        ui.Separator();
        DrawReset(ui);
    }

    private void SetPlanetMap(bool on)
    {
        bool builtIn = settings.Worldtype == settings.BuiltInWorldtype;
        settings.PlanetMap = on;
        if (on)
        {
            settings.WrapWorld = true;
            settings.SetMapSize(PlanetStore.MapSize);
        }
        // On a planet the graph only shapes the rock, so each kind has its own. One the player chose stays.
        if (builtIn) SetWorldtype(settings.BuiltInWorldtype);
    }

    private void SetWorldtype(string graph)
    {
        settings.Worldtype = _worldtypeText = graph;
        _worldtypeMessage = null;
        _confirmReset = false;
    }

    private void DrawWorldGraph(Ui ui)
    {
        // World graph: an encoded FastNoise2 node tree, e.g. copied with F8 or from the Node Editor.
        _worldtypeText ??= settings.Worldtype;
        ui.Label(T("menu.settings.world_graph"));
        ui.TextEditSingleline(ref _worldtypeText);
        // Applied only on a click, so half-typed text never becomes the world graph.
        string? candidate = null;
        if (ui.Button(T("menu.settings.world_graph.apply")).Clicked) candidate = _worldtypeText.Trim();
        if (ui.Button(T("menu.settings.world_graph.paste")).Clicked) candidate = clipboard()?.Trim();
        if (candidate != null)
        {
            if (NoiseCalculator.IsValidNodeTree(candidate))
                SetWorldtype(candidate);
            else _worldtypeMessage = T("menu.settings.world_graph.invalid");
            _worldtypeText = settings.Worldtype;
        }
        bool isDefault = settings.Worldtype == settings.BuiltInWorldtype;
        ui.Label(_worldtypeMessage ?? (isDefault ? T("menu.settings.world_graph.default") : T("menu.settings.world_graph.custom")));
        if (!isDefault && ui.Button(T("menu.settings.world_graph.default")).Clicked)
            SetWorldtype(settings.BuiltInWorldtype);
    }

    private void DrawReset(Ui ui)
    {
        // Edits are saved per seed and world graph; resetting deletes only this world's edits.
        string root = settings.SaveDirectory ?? GameSettings.DefaultSaveDirectory;
        if (ChunkStore.HasSavedWorld(root, settings.Seed, settings.Worldtype))
        {
            if (ui.Button(_confirmReset ? T("menu.settings.reset.confirm") : T("menu.settings.reset")).Clicked)
            {
                if (_confirmReset)
                    ChunkStore.DeleteWorld(root, settings.Seed, settings.Worldtype);
                _confirmReset = !_confirmReset;
            }
        }
        else ui.Label(T("menu.settings.reset.nothing"));
    }

    public void Closed() => _confirmReset = false;
}
