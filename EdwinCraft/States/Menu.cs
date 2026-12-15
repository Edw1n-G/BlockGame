using EdwinCraft.Input;
using EdwinCraft.Core.Settings;
using EdwinCraft.Window;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;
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

    // Saved worlds of the current world graph, rescanned every 2 s (the folder scan touches every world directory).
    private IReadOnlyList<EdwinCraft.Core.Terrain.Persistence.ChunkStore.SavedWorld> _worlds = [];
    private DateTime _worldsScanned = DateTime.MinValue;
    private string? _worldsWorldtype;
    /// <summary>How many saved worlds the menu lists.</summary>
    private const int ListedWorlds = 6;

    // Joining a server: the typed address and name, the connection while it is being made, and the last failure.
    private string _serverText = $"127.0.0.1:{EdwinCraft.Networking.NetworkOptions.DefaultPort}";
    private string _playerName = "Spieler";
    private EdwinCraft.Networking.NetworkClient? _joining;
    private string? _joinMessage;
    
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
        if (_joining is not { } client) return;
        client.Update();
        switch (client.State)
        {
            case EdwinCraft.Networking.ClientState.Synchronizing or EdwinCraft.Networking.ClientState.Playing:
                // Welcomed: generate the server's world and hand the connection to the game.
                var settings = GameSettings.Current;
                var restore = settings.Clone();
                EdwinCraft.Systems.PendingJoin.ApplyWorld(settings, client.Welcome!.World, _serverText.Trim());
                EdwinCraft.Systems.PendingJoin.Next = new EdwinCraft.Systems.PendingJoin(client, _serverText.Trim(), restore);
                _joining = null;
                _manager.StateChange(new Game());
                break;
            case EdwinCraft.Networking.ClientState.Failed or EdwinCraft.Networking.ClientState.Disconnected:
                _joinMessage = T("menu.join.failed", client.FailureReason ?? "?");
                client.Dispose();
                _joining = null;
                break;
        }
    }

    /// <summary>Starts connecting to the typed server ("host:port", or a host for the default port).</summary>
    private void Join()
    {
        string text = _serverText.Trim();
        string host = text;
        int port = EdwinCraft.Networking.NetworkOptions.DefaultPort;
        int colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out int parsed) && parsed is > 0 and <= 65535)
        {
            host = text[..colon];
            port = parsed;
        }
        if (host.Length == 0 || _playerName.Trim().Length == 0) return;
        var registry = EdwinCraft.Core.Blocks.BlockDefinitionLoader.Current;
        var options = new EdwinCraft.Networking.NetworkOptions();
        var client = new EdwinCraft.Networking.NetworkClient(new EdwinCraft.Networking.LiteNetTransport(options), options,
            EdwinCraft.Core.Blocks.BlockManifest.From(registry).Fingerprint);
        try
        {
            client.Connect(host, port, _playerName.Trim());
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or ArgumentException)
        {
            _joinMessage = T("menu.join.failed", e.Message);
            client.Dispose();
            return;
        }
        _joining = client;
        _joinMessage = null;
    }

    /// <summary>Bottom-left panel: join a server by address.</summary>
    private void DrawJoin(Context ctx)
    {
        new Area("JoinArea")
            .Anchor(Align2.LeftBottom, new EVec2(30, -20))
            .Show(ctx, ui => new Frame
                {
                    Fill = Color32.FromBlackAlpha(170), InnerMargin = Margin.Same(12),
                    CornerRadius = new CornerRadius { Nw = 8, Ne = 8, Sw = 8, Se = 8 }
                }
                .Show(ui, panel =>
                {
                    panel.Heading(T("menu.join"));
                    panel.Label(T("menu.join.server"));
                    panel.TextEditSingleline(ref _serverText);
                    panel.Label(T("menu.join.name"));
                    panel.TextEditSingleline(ref _playerName);
                    if (_joining != null)
                    {
                        panel.Label(T("menu.join.connecting", _serverText.Trim()));
                        if (panel.Button(T("menu.join.cancel")).Clicked)
                        {
                            _joining.Dispose();
                            _joining = null;
                        }
                    }
                    else if (panel.Button(T("menu.join.button")).Clicked) Join();
                    if (_joinMessage != null) panel.Label(_joinMessage);
                    panel.Label(T("menu.join.hint"));
                }));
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
        // Leaving the menu any other way than through a successful join drops a half-made connection.
        _joining?.Dispose();
        _joining = null;
        _uiIntegration?.Dispose();
        _uiIntegration = null;
        return true;
    }

    /// <summary>Left panel: start a new world on an unused seed, or continue one of the saved worlds.</summary>
    private void DrawWorlds(Context ctx)
    {
        var settings = GameSettings.Current;
        string root = settings.SaveDirectory ?? GameSettings.DefaultSaveDirectory;
        if (DateTime.UtcNow - _worldsScanned > TimeSpan.FromSeconds(2) || _worldsWorldtype != settings.Worldtype)
        {
            try { _worlds = EdwinCraft.Core.Terrain.Persistence.ChunkStore.ListWorlds(root, settings.Worldtype); }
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
                        EdwinCraft.Core.Terrain.Persistence.ChunkStore.FreeSeed(root, settings.Worldtype, Random.Shared.Next(1, 1001), 1000) is { } fresh)
                    {
                        settings.Seed = fresh;
                        _confirmReset = false;
                        _manager.StateChange(new Game());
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
                                _confirmReset = false;
                                _manager.StateChange(new Game());
                            }
                            row.Label(T("menu.worlds.entry", world.Seed, world.LastSavedUtc.ToLocalTime()));
                        });
                    }
                    if (_worlds.Count > ListedWorlds) panel.Label(T("menu.worlds.more", _worlds.Count - ListedWorlds));
                }));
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
                    
                    if (frameUi.Button(T("menu.start")).Clicked)
                    {
                        _manager.StateChange(new Game());
                    }

                    if (frameUi.Button(T("menu.settings")).Clicked)
                    {
                        _showSettings = !_showSettings; 
                    }

                    if (frameUi.Button(T("menu.quit")).Clicked)
                    {
                        _manager.CloseEngine(); 
                    }
                });
            });
        
        DrawWorlds(ctx);
        DrawJoin(ctx);

        if (_showSettings)
        {
            new Egui.Containers.Window(T("menu.settings.title"))
                .Resizable((false, false))
                .Show(ctx, ui =>
                {
                    int dist = GameSettings.Current.RenderDistance;
                    if (ui.Add(new Egui.Widgets.Slider<int>(ref dist, GameSettings.MinimumRenderDistance, 40).Text(T("menu.settings.render_distance"))).Changed)
                    {
                        GameSettings.Current.SetRenderDistance(dist);
                    }
                    
                    int size = GameSettings.Current.MapSize;
                    if (ui.Add(new Egui.Widgets.Slider<int>(ref size, 10, GameSettings.MaxMapSize).Text(T("menu.settings.world_size"))).Changed)
                    {
                        GameSettings.Current.SetMapSize(GameSettings.TileableMapSize(size));
                    }
                    
                    var settings = GameSettings.Current;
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
                    if (ui.Button(T("menu.settings.world_graph.paste")).Clicked) candidate = _inputManager.GetClipboardText()?.Trim();
                    if (candidate != null)
                    {
                        if (EdwinCraft.Core.Terrain.Generation.Noise.NoiseCalculator.IsValidNodeTree(candidate))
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
                    if (EdwinCraft.Core.Terrain.Persistence.ChunkStore.HasSavedWorld(root, settings.Seed, settings.Worldtype))
                    {
                        if (ui.Button(_confirmReset ? T("menu.settings.reset.confirm") : T("menu.settings.reset")).Clicked)
                        {
                            if (_confirmReset)
                                EdwinCraft.Core.Terrain.Persistence.ChunkStore.DeleteWorld(root, settings.Seed, settings.Worldtype);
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
                        // Generated from the action table, so it always matches the keys (and the player's own bindings).
                        // The menu lists the play keys; the pause menu's "Steuerung" lists all of them.
                        new Egui.Grid("menu_controls").Show(frameUi, grid =>
                        {
                            foreach (var (keys, label) in _inputManager.ControlRows(a => a.Category is ActionCategory.Movement or ActionCategory.Blocks or ActionCategory.Window))
                            {
                                grid.Label(keys);
                                grid.Label(label);
                                grid.EndRow();
                            }
                        });
                        frameUi.Label(T("menu.controls.hint"));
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
