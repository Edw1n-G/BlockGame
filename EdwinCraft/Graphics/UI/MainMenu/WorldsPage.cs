using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Graphics.UI.Pages;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>All saved worlds: play, rename or delete one, or make a new one with a name and a seed.</summary>
/// <param name="play">Starts the world of the current settings.</param>
internal sealed class WorldsPage(GameSettings settings, WorldLibrary library, Action play) : IUiPage
{
    private IReadOnlyList<WorldEntry>? _worlds;
    private string _newName = "", _newSeed = "";
    private bool _newCanFly = true;
    private Difficulty _newDifficulty = Difficulty.Normal;
    private string? _message;
    // The world whose name is being typed, and the one whose deletion waits for a second click.
    private string? _renaming, _deleting;
    private string _nameText = "";

    /// <summary>What a world is called in lists.</summary>
    public static string NameOf(WorldEntry world) => world.Name ?? T("menu.worlds.unnamed", world.Seed);

    /// <summary>Makes the settings those of a saved world; the rest comes from its world.json when it opens.</summary>
    public static void Choose(GameSettings settings, WorldEntry world)
    {
        settings.Seed = world.Seed;
        settings.Worldtype = world.Worldtype;
    }

    public void Draw(Ui ui, Action close)
    {
        ui.Horizontal(row =>
        {
            row.Heading(T("menu.worlds"));
            if (row.Button(T("controls.back")).Clicked) close();
        });
        ui.Separator();
        DrawNew(ui);
        ui.Separator();
        _worlds ??= Load();
        if (_worlds.Count == 0) ui.Label(T("menu.worlds.none"));
        ScrollArea.Vertical.AutoShrink((false, false)).Show(ui, list =>
        {
            foreach (var world in _worlds) DrawWorld(list, world);
        });
        // Read again in the next frame after a change.
        if (_changed) (_worlds, _changed) = (null, false);
    }

    private bool _changed;

    private IReadOnlyList<WorldEntry> Load()
    {
        try { return library.List(settings.Worldtype); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _message = T("menu.worlds.failed", e.Message);
            return [];
        }
    }

    private void DrawNew(Ui ui)
    {
        ui.Horizontal(row =>
        {
            row.Label(T("menu.worlds.name"));
            row.TextEditSingleline(ref _newName);
        });
        ui.Horizontal(row =>
        {
            row.Label(T("menu.worlds.seed", WorldLibrary.MaxSeed));
            row.TextEditSingleline(ref _newSeed);
        });
        WorldRules.DrawMode(ui, ref _newCanFly);
        WorldRules.DrawDifficulty(ui, ref _newDifficulty);
        if (ui.Button(T("menu.worlds.create")).Clicked) Create();
        if (_message != null) ui.ColoredLabel(UiTheme.Info, _message);
    }

    private void Create()
    {
        int? seed = _newSeed.Trim().Length == 0 ? library.FreeSeed(settings.Worldtype) : int.TryParse(_newSeed, out int typed) ? typed : 0;
        if (seed is not (>= 1 and <= WorldLibrary.MaxSeed)) _message = T("menu.worlds.bad_seed", WorldLibrary.MaxSeed);
        else
        {
            (settings.CanFly, settings.Difficulty) = (_newCanFly, _newDifficulty);
            if (library.TryCreate(settings, seed.Value, _newName)) play();
            else _message = T("menu.worlds.not_created", seed);
        }
    }

    private void DrawWorld(Ui list, WorldEntry world) => list.Horizontal(row =>
    {
        if (row.Button(T("menu.worlds.play")).Clicked)
        {
            Choose(settings, world);
            play();
        }
        if (_renaming == world.Directory)
        {
            row.TextEditSingleline(ref _nameText);
            if (row.Button(T("menu.worlds.rename.save")).Clicked)
            {
                Try(() => library.TryRename(world, _nameText, settings));
                _renaming = null;
            }
            if (row.Button(T("menu.worlds.cancel")).Clicked) _renaming = null;
            return;
        }
        if (_deleting == world.Directory)
        {
            row.Label(T("menu.worlds.delete.question", NameOf(world)));
            if (row.Button(T("menu.worlds.delete.confirm")).Clicked)
            {
                Try(() => library.Delete(world));
                _deleting = null;
            }
            if (row.Button(T("menu.worlds.cancel")).Clicked) _deleting = null;
            return;
        }
        if (row.Button(T("menu.worlds.rename")).Clicked) (_renaming, _deleting, _nameText) = (world.Directory, null, world.Name ?? "");
        if (row.Button(T("menu.worlds.delete")).Clicked) (_deleting, _renaming) = (world.Directory, null);
        row.ColoredLabel(Color32.White, NameOf(world));
        row.ColoredLabel(Color32.FromGray(150), T("menu.worlds.entry", world.Seed, world.LastPlayedUtc.ToLocalTime()));
        if (!world.CanFly) row.ColoredLabel(UiTheme.Info, T("world.mode.survival"));
        if (world.Worldtype != settings.Worldtype) row.ColoredLabel(Color32.FromGray(150), T("menu.worlds.other_graph"));
    });

    private void Try(Func<bool> change)
    {
        _message = null;
        _changed = true;
        try { if (!change()) _message = T("menu.worlds.failed", ""); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _message = T("menu.worlds.failed", e.Message); }
    }

    /// <summary>Escape first gives up what was begun in the list.</summary>
    public bool Back()
    {
        if (_renaming == null && _deleting == null) return false;
        (_renaming, _deleting) = (null, null);
        return true;
    }
}
