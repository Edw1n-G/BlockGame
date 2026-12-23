using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Terrain.Persistence;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>The start menu's settings: view distance and what the next world is made of.</summary>
internal sealed class MenuSettingsWindow(GameSettings settings, Func<string?> clipboard) : IUiElement
{
    private readonly IReadOnlyList<(string Language, string Name)> _languages = Languages();
    private bool _confirmReset;
    private string? _worldtypeText;
    private string? _worldtypeMessage;

    public bool Visible { get; set; }

    public void Draw(Context ctx)
    {
        if (!Visible) return;
        new Egui.Containers.Window(T("menu.settings.title"))
            .Id(new Id("menu-settings")) // The title changes with the language.
            .Resizable((false, false))
            .Show(ctx, ui =>
            {
                DrawLanguages(ui);
                int dist = settings.RenderDistance;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref dist, GameSettings.MinimumRenderDistance, 40).Text(T("menu.settings.render_distance"))).Changed)
                {
                    settings.SetRenderDistance(dist);
                }
                
                int size = settings.MapSize;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref size, 10, GameSettings.MaxMapSize).Text(T("menu.settings.world_size"))).Changed)
                {
                    settings.SetMapSize(GameSettings.TileableMapSize(size));
                }
                
                // Planet: crossing the border leads to the opposite side; the terrain blends across it.
                bool wrap = settings.WrapWorld;
                if (ui.Checkbox(ref wrap, T("menu.settings.planet")).Changed)
                    settings.WrapWorld = wrap;

                int seed = settings.Seed;
                if (ui.Add(new Egui.Widgets.Slider<int>(ref seed, 1, 1000).Text(T("menu.settings.seed"))).Changed)
                {
                    settings.Seed = seed;
                    _confirmReset = false;
                }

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
                    {
                        settings.Worldtype = candidate;
                        _worldtypeMessage = null;
                        _confirmReset = false;
                    }
                    else _worldtypeMessage = T("menu.settings.world_graph.invalid");
                    _worldtypeText = settings.Worldtype;
                }
                bool isDefault = settings.Worldtype == GameSettings.DefaultWorldtype;
                ui.Label(_worldtypeMessage ?? (isDefault ? T("menu.settings.world_graph.default") : T("menu.settings.world_graph.custom")));
                if (!isDefault && ui.Button(T("menu.settings.world_graph.default")).Clicked)
                {
                    settings.Worldtype = GameSettings.DefaultWorldtype;
                    _worldtypeText = settings.Worldtype;
                    _worldtypeMessage = null;
                    _confirmReset = false;
                }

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

                // Development tool: the world follows the tree selected in a running FastNoise2 Node Editor.
                bool nodeEditor = settings.NodeEditorLink;
                if (ui.Checkbox(ref nodeEditor, T("menu.settings.node_editor")).Changed)
                    settings.NodeEditorLink = nodeEditor;

                if (ui.Button(T("menu.settings.close")).Clicked)
                {
                    Visible = false;
                    _confirmReset = false;
                }
            });
    }

    /// <summary>All languages in a list; a choice holds at once and is saved with the other settings.</summary>
    private void DrawLanguages(Ui ui) => ui.Horizontal(row =>
    {
        row.Label(T("menu.settings.language"));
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
    });
}
