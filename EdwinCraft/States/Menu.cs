using EdwinCraft.Input;
using EdwinCraft.Core.Settings;
using EdwinCraft.Window;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Egui;
using Egui.Containers;
namespace EdwinCraft.States;

/// <summary>Displays the main menu, settings, and control hints.</summary>
public class Menu : IStates
{
    private GL _gl = null!;
    
    private IInputContext _inputContext = null!;
    
    private InputManager _inputManager = null!;
    
    private StateManager _manager = null!;

    private GameEguiIntegration? _uiIntegration;
    
    private bool _showSettings = false;
    private bool _confirmReset;
    private string? _worldtypeText;
    private string? _worldtypeMessage;
    
    public void Enter(GL gl, IInputContext inputContext,InputManager inputManager, StateManager manager)
    {
        _gl = gl;
        _inputContext = inputContext;
        _manager = manager;
        _inputManager = inputManager;
        _inputManager.UnlockMouse();
        
        foreach (var mouse in _inputContext.Mice)
        {
            mouse.Cursor.CursorMode = CursorMode.Normal;
        }
        
        //Egui.NET
        var uiContext = new Context();
        
        _uiIntegration = new GameEguiIntegration(uiContext, WindowSetup.Window, _inputContext, _inputManager);
    }

    public void Update(double delta)
    {
        
    }

    public void Render(double delta)
    {
        _gl.ClearColor(0.1f, 0.15f, 0.2f, 1.0f);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        
        _uiIntegration?.Run(ctx => Draw(ctx));
    }

    public void FramebufferResize(Vector2D<int> newSize)
    {
        
    }

    public bool TryExit()
    {
        _uiIntegration?.Dispose();
        _uiIntegration = null;
        return true;
    }

    public void Draw(Context ctx)
    {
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
                    
                    if (frameUi.Button("Spiel starten").Clicked)
                    {
                        _manager.StateChange(new Game());
                    }

                    if (frameUi.Button("Einstellungen").Clicked)
                    {
                        _showSettings = !_showSettings; 
                    }

                    if (frameUi.Button("Beenden").Clicked)
                    {
                        _manager.CloseEngine(); 
                    }
                });
            });
        
        if (_showSettings)
        {
            new Egui.Containers.Window("Menü Einstellungen")
                .Resizable((false, false))
                .Show(ctx, ui =>
                {
                    int dist = GameSettings.Current.RenderDistance;
                    if (ui.Add(new Egui.Widgets.Slider<int>(ref dist, GameSettings.MinimumRenderDistance, 40).Text("Render Distance")).Changed)
                    {
                        GameSettings.Current.SetRenderDistance(dist);
                    }
                    
                    int size = GameSettings.Current.MapSize;
                    if (ui.Add(new Egui.Widgets.Slider<int>(ref size, 1, 500).Text("World size (in Chunks)")).Changed)
                    {
                        GameSettings.Current.SetMapSize(size);
                    }
                    
                    var settings = GameSettings.Current;
                    // Planet: crossing the border leads to the opposite side; the terrain blends across it.
                    bool wrap = settings.WrapWorld;
                    if (ui.Checkbox(ref wrap, "Planet (Welt umrunden)").Changed)
                        settings.WrapWorld = wrap;

                    int seed = settings.Seed;
                    if (ui.Add(new Egui.Widgets.Slider<int>(ref seed, 1, 1000).Text("Seed")).Changed)
                    {
                        settings.Seed = seed;
                        _confirmReset = false;
                    }

                    // World graph: an encoded FastNoise2 node tree, e.g. copied with F8 or from the Node Editor.
                    _worldtypeText ??= settings.Worldtype;
                    ui.Label("Weltgraph (FastNoise2 Node Tree):");
                    ui.TextEditSingleline(ref _worldtypeText);
                    // Applied only on a click, so half-typed text never becomes the world graph.
                    string? candidate = null;
                    if (ui.Button("Übernehmen").Clicked) candidate = _worldtypeText.Trim();
                    if (ui.Button("Aus Zwischenablage").Clicked) candidate = _inputManager.GetClipboardText()?.Trim();
                    if (candidate != null)
                    {
                        if (EdwinCraft.Core.Terrain.Generation.Noise.NoiseCalculator.IsValidNodeTree(candidate))
                        {
                            settings.Worldtype = candidate;
                            _worldtypeMessage = null;
                            _confirmReset = false;
                        }
                        else _worldtypeMessage = "Ungültiger Node Tree, der vorherige gilt weiter";
                        _worldtypeText = settings.Worldtype;
                    }
                    bool isDefault = settings.Worldtype == GameSettings.DefaultWorldtype;
                    ui.Label(_worldtypeMessage ?? (isDefault ? "Standard-Weltgraph" : "Eigener Weltgraph"));
                    if (!isDefault && ui.Button("Standard-Weltgraph").Clicked)
                    {
                        settings.Worldtype = GameSettings.DefaultWorldtype;
                        _worldtypeText = settings.Worldtype;
                        _worldtypeMessage = null;
                        _confirmReset = false;
                    }

                    // Edits are saved per seed and world graph; resetting deletes only this world's edits.
                    string root = settings.SaveDirectory ?? GameSettings.DefaultSaveDirectory;
                    if (EdwinCraft.Core.Terrain.Persistence.ChunkStore.HasSavedWorld(root, settings.Seed, settings.Worldtype))
                    {
                        if (ui.Button(_confirmReset ? "Wirklich zurücksetzen? Änderungen gehen verloren" : "Welt zurücksetzen").Clicked)
                        {
                            if (_confirmReset)
                                EdwinCraft.Core.Terrain.Persistence.ChunkStore.DeleteWorld(root, settings.Seed, settings.Worldtype);
                            _confirmReset = !_confirmReset;
                        }
                    }
                    else ui.Label("Keine gespeicherten Änderungen für diese Welt");

                    // Development tool: the world follows the tree selected in a running FastNoise2 Node Editor.
                    bool nodeEditor = settings.NodeEditorLink;
                    if (ui.Checkbox(ref nodeEditor, "Node Editor Live-Link (Entwicklung)").Changed)
                        settings.NodeEditorLink = nodeEditor;

                    if (ui.Button("Schließen").Clicked)
                    {
                        _showSettings = false;
                        _confirmReset = false;
                    }
                });
        }
        
        new Egui.Containers.Area("Controlls")
                .Anchor(Align2.RightBottom, new EVec2(20, 10))
                .Show(ctx, ui =>
                {
                    var backgroundFrame = new Egui.Containers.Frame
                    {
                        Fill = Color32.Black,
                        CornerRadius = new CornerRadius { Nw = 5, Ne = 5, Sw = 5, Se = 5 }
                    };

                    backgroundFrame.Show(ui, frameUi =>
                    {
                        frameUi.Label("WASD Shift Space - Movement");
                        frameUi.Label("Esc - Pause Menu");
                        frameUi.Label("F - Mouse Toggle");
                        frameUi.Label("F1 - Debug Camera");
                        frameUi.Label("G / Double Space - Walk / Fly");
                        frameUi.Label("Shift (walking) - Sneak");
                        frameUi.Label("Left Ctrl - Sprint");
                        frameUi.Label("1-9 / Wheel - Select Block");
                        frameUi.Label("Middle Click - Pick Block");
                        frameUi.Label("C (hold) - Zoom");
                        frameUi.Label("F2 - Screenshot");
                        frameUi.Label("F3 - Hide / Show Debug UI");
                        frameUi.Label("F5 - Third Person");
                        frameUi.Label("F6 - Terrain to Node Editor (Live-Link)");
                        frameUi.Label("F7 - Start Node Editor (Live-Link)");
                        frameUi.Label("F8 - Copy terrain tree (Live-Link)");
                        frameUi.Label("F9 - Wireframe");
                        frameUi.Label("F10 - Chunk border");
                        frameUi.Label("F11 - Fullscreen");
                        frameUi.Label("F12 - Borderless Fullscreen");
                    });
                });

        new Egui.Containers.Area("Pfp")
            .Anchor(Align2.RightTop, new EVec2(10, 10))
            .Show(ctx, ui =>
            {
                ui.Add(new Egui.Widgets.Image(EguiHelpers.IncludeImageResource("Core.images.me.png"))
                    .FitToExactSize((128f, 128f)));
            });
    }
}
