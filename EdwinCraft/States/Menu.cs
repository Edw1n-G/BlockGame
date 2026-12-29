using EdwinCraft.Core.Content;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Controls;
using EdwinCraft.Graphics.UI.MainMenu;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Graphics.UI.Settings;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Input;
using EdwinCraft.Systems;
using Silk.NET.Input;
using Silk.NET.Maths;
using EdwinCraft.Graphics.Vulkan;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;
namespace EdwinCraft.States;

/// <summary>Before a game: the <see cref="StartMenu"/> and the pages it opens.</summary>
/// <param name="lost">The connection that the game before lost, to say so and try again.</param>
public class Menu(AppSession app, LostConnection? lost = null) : IStates
{
    private Gpu _gpu = null!;
    
    private IInputContext _inputContext = null!;
    
    private InputManager _inputManager = null!;
    
    private StateManager _manager = null!;

    private GameEguiIntegration? _uiIntegration;

    private PageStack _pages = null!;
    private JoinPage _join = null!;
    private StartMenu _menu = null!;
    private Context? _context;
    // The mods the UI was given its look from.
    private ContentSet? _look;
    
    public void Enter(Gpu gpu, IInputContext inputContext, InputManager inputManager, StateManager manager)
    {
        _gpu = gpu;
        _inputContext = inputContext;
        _manager = manager;
        _inputManager = inputManager;
        _inputManager.UnlockMouse();
        
        foreach (var mouse in _inputContext.Mice)
        {
            mouse.Cursor.CursorMode = CursorMode.Normal;
        }
        
        if (ContentFolders.Outdated) ReadMods();
        _pages = new PageStack(inputManager);
        var settings = app.Settings;
        var library = new WorldLibrary(settings.SaveDirectory ?? GameSettings.DefaultSaveDirectory);
        _join = new JoinPage(settings, join => _manager.StateChange(new Game(app, join)));
        _menu = new StartMenu(
        [
            new(() => T("menu.start"), Play, () => T("menu.worlds.chosen", settings.Seed)),
            new(() => T("menu.worlds.new"), () => PlayNew(settings, library)),
            new(() => T("menu.worlds"), () => _pages.Open(new WorldsPage(settings, library, Play))),
            new(() => T("menu.join"), () => _pages.Open(_join)),
            new(() => T("menu.settings"), () => _pages.Open(SettingsPage.ForMenu(settings, _inputManager.GetClipboardText, ReadMods))),
            new(() => T("menu.mods", ContentFolders.Mods.Mods.Count(mod => mod.Loaded)), () => _pages.Open(new ModsPage(settings, ReadMods))),
            new(() => T("menu.controls"), () => _pages.Open(new ControlsPage(_inputManager.Bindings, settings))),
            new(() => T("menu.quit"), () => _manager.CloseEngine()),
        ]);
        if (lost != null)
        {
            _join.TakeLost(lost);
            _pages.Open(_join);
        }

        //Egui.NET
        var uiContext = new Context();
        UiTheme.Apply(uiContext);
        LanguageFonts.AddAll(uiContext); // The list of languages shows all their names.
        
        (_context, _look) = (uiContext, ContentFolders.Of());
        _uiIntegration = new GameEguiIntegration(gpu, uiContext, app.Window, _inputContext, _inputManager);
    }

    private void ReadMods() => ModLoading.Run(app.Settings, _inputManager.Bindings);

    public void Update(double delta) => _join.Update();

    private void Play()
    {
        var settings = app.Settings;
        // Asked here and not in the game: a saved world keeps what it was made with, whatever the settings say now.
        var planet = PlanetStore.For(settings);
        if (planet == null || planet.Exists) StartGame();
        else _pages.Open(new PlanetPage(planet, StartGame));
    }

    private void StartGame() => _manager.StateChange(new Game(app));

    /// <summary>Starts a world on a seed that has none yet.</summary>
    private void PlayNew(GameSettings settings, WorldLibrary library)
    {
        if (library.FreeSeed(settings.Worldtype) is not { } fresh) return;
        settings.Seed = fresh;
        // Not those of the world played last; the page with all worlds offers a choice.
        (settings.CanFly, settings.Difficulty) = (true, Difficulty.Normal);
        Play();
    }

    public void Render(double delta)
    {
        _gpu.Clear(new(0, 0, 0, 1));
        // A mod that changes the look was switched on or off.
        if (_context is { } context && _look != ContentFolders.Of())
        {
            _look = ContentFolders.Of();
            UiTheme.Apply(context);
            LanguageFonts.AddAll(context);
        }
        _uiIntegration?.Run(ctx => Draw(ctx), app.Settings.UiSize);
    }

    public void FramebufferResize(Vector2D<int> newSize)
    {
        
    }

    public bool TryExit()
    {
        _pages.CloseAll();
        _join.Dispose();
        _uiIntegration?.Dispose();
        _uiIntegration = null;
        _context = null;
        return true;
    }

    public void Draw(Context ctx)
    {
        if (app.Settings.FilmGrain) UiSkin.PaintGrain(ctx);
        if (_pages.Draw(ctx)) return;

        _menu.Draw(ctx);
        new Area("Pfp").At(UiTheme.Look.Places.StartPicture).Show(ctx, ui =>
            ui.Add(new Egui.Widgets.Image(EguiHelpers.IncludeImageResource("Core.images.me.png")).FitToExactSize((96f, 96f))));
    }
}
