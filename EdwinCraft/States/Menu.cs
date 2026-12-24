using EdwinCraft.Core.Content;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Controls;
using EdwinCraft.Graphics.UI.MainMenu;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Graphics.UI.Settings;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Input;
using EdwinCraft.Window;
using Silk.NET.Input;
using Silk.NET.Maths;
using EdwinCraft.Graphics.Vulkan;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;
namespace EdwinCraft.States;

/// <summary>The start menu: its buttons, and the panels and pages around them (<see cref="IUiElement"/>).</summary>
public class Menu : IStates
{
    private Gpu _gpu = null!;
    
    private IInputContext _inputContext = null!;
    
    private InputManager _inputManager = null!;
    
    private StateManager _manager = null!;

    private GameEguiIntegration? _uiIntegration;

    private PageStack _pages = null!;
    private JoinPanel _join = null!;
    private IUiElement[] _elements = [];
    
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
        _join = new JoinPanel(GameSettings.Current, Play);
        _join.TakeLost();
        var library = new WorldLibrary(GameSettings.Current.SaveDirectory ?? GameSettings.DefaultSaveDirectory);
        var worlds = new WorldsPanel(GameSettings.Current, library, Play, () => _pages.Open(new WorldsPage(GameSettings.Current, library, Play)));
        _elements = [worlds, _join, new ControlsHint(inputManager)];

        //Egui.NET
        var uiContext = new Context();
        LanguageFonts.AddAll(uiContext); // The list of languages shows all their names.
        
        _uiIntegration = new GameEguiIntegration(gpu, uiContext, WindowSetup.Window, _inputContext, _inputManager);
    }

    private static void ReadMods()
    {
        ContentFolders.UseMods(ModOptions.ForPlayer(GameSettings.Current));
        Load(Language); // Mods bring texts, too.
    }

    public void Update(double delta) => _join.Update();

    private void Play() => _manager.StateChange(new Game());

    public void Render(double delta)
    {
        _gpu.Clear(new(0.1f, 0.15f, 0.2f, 1));
        
        _uiIntegration?.Run(ctx => Draw(ctx));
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
        return true;
    }

    public void Draw(Context ctx)
    {
        if (_pages.Draw(ctx)) return;

        new Area("MainMenuArea")
            .Anchor(Align2.CenterCenter, new EVec2(0, 0))
            .Show(ctx, ui =>
            {
                var backgroundFrame = new Frame
                {
                    Fill = Color32.DarkBlue,
                    CornerRadius = new CornerRadius { Nw = 10, Ne = 10, Sw = 10, Se = 10 }
                };

                backgroundFrame.Show(ui, frameUi =>
                {
                    frameUi.Heading("EdwinCraft");
                    frameUi.Label("Version 0.12.0 Alpha");
                    
                    frameUi.Separator();
                    
                    if (frameUi.Button(T("menu.start")).Clicked)
                    {
                        Play();
                    }

                    if (frameUi.Button(T("menu.settings")).Clicked)
                    {
                        _pages.Open(SettingsPage.ForMenu(GameSettings.Current, _inputManager.GetClipboardText, ReadMods));
                    }

                    if (frameUi.Button(T("menu.mods", ContentFolders.Mods.Mods.Count(mod => mod.Loaded))).Clicked)
                    {
                        _pages.Open(new ModsPage(GameSettings.Current));
                    }

                    if (frameUi.Button(T("menu.controls")).Clicked)
                    {
                        _pages.Open(new ControlsPage(_inputManager.Bindings, GameSettings.Current));
                    }

                    if (frameUi.Button(T("menu.quit")).Clicked)
                    {
                        _manager.CloseEngine(); 
                    }
                });
            });

        foreach (var element in _elements) element.Draw(ctx);

        new Egui.Containers.Area("Pfp")
            .Anchor(Align2.RightTop, new EVec2(10, 10))
            .Show(ctx, ui =>
            {
                ui.Add(new Egui.Widgets.Image(EguiHelpers.IncludeImageResource("Core.images.me.png"))
                    .FitToExactSize((128f, 128f)));
            });
    }
}
