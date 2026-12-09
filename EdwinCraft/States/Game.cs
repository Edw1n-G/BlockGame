using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Input;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Systems;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Terrain.Selection;
using EdwinCraft.Textures;
using EdwinCraft.Window;
using System.Numerics;
using Egui;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;

namespace EdwinCraft.States;

/// <summary>
/// Owns one running world: the engine context, the player, chunk streaming, the renderer and the UI, and the ordered
/// list of feature systems (<see cref="IGameSystem"/>) that plug into its frame, tick, save and exit. New features go
/// into their own system rather than into this class. Frame benchmarks create no systems.
/// </summary>
public class Game : IStates
{
    private long _fpsStart = System.Diagnostics.Stopwatch.GetTimestamp();
    private int _fpsFrames;
    public static double FrameMilliseconds;
    /// <summary>Longest gap between two frames in the last second (debug overlay): shows hitches that the average hides.</summary>
    public static double WorstFrameMilliseconds;
    private double _worstFrameSoFar;
    private long _lastFrameStart;
    private EdwinCraft.Diagnostics.FrameBenchmarkRun? _benchmark;
    private EngineContext _context = null!;
    private TextureArray? _terrainTexture;
    private GameResources? _resources;

    private static Renderer _playerRenderer = null!;
    private RetroPostProcess? _retro; // Created on first use of the PS1 look.
    private static ChunkProvider _chunkProvider = null!;
    private static ChunkRequestor _chunkRequestor = null!;
    private static LodRingRequestor _lodRing = null!;
    public static float Fps = 0;

    private static GL _gl = null!;
    private static InputManager _inputManager = null!;
    private static PlayerCharacter _player = null!;
    private static PlayerMovement _playerMovement = null!;
    private static readonly Vector3 PlayerStartPosition = new Vector3(0, 100, 0);

    private static UIManager _uiManager = null!;
    private static Context _uiContext = null!;
    private static GameEguiIntegration _uiIntegration = null!; // Connect Egui to the Silk.NET window and input events.

    // Feature systems, in update order. Typed references below are for the few places Game itself needs them.
    private readonly List<IGameSystem> _systems = [];
    private static CameraRig? _cameras;
    private static Weather? _weather;
    private static DensityProbe? _density;
    private Ambience? _ambience;
    private Screenshots? _screenshots;
    private BlockParticles? _particles;
    private CharacterCast? _characters;

    // The frame-rate independent simulation tick (GameSettings.UpdateRate, 60 Hz). Camera, input and visuals
    // run every frame in Update; world simulation runs here, and so will syncing player movement with a server.
    private readonly FixedTick _tick = new(GameSettings.Current.UpdateRate > 0 ? GameSettings.Current.UpdateRate : GameSettings.DefaultUpdateRate);

    /// <summary>Simulation tick rate in ticks per second.</summary>
    public double TickRate => 1 / _tick.StepSeconds;

    // ---- Read by the UI and the renderer (to be replaced by an explicit view model) ----

    /// <summary>Current time of day (see <see cref="DayCycle"/>).</summary>
    public static float TimeOfDay { get; internal set; } = DayCycle.StartTime;
    /// <summary>Selected placement block for the UI overlay.</summary>
    public static string SelectedBlockName => _player?.SelectedBlockName ?? "";
    public static ushort SelectedBlockId => _player?.SelectedBlockId ?? 0;
    /// <summary>The player's hotbar slots (key, block, label); empty outside a world.</summary>
    public static IReadOnlyList<(int Key, ushort BlockId, string Label)> HotbarLabels =>
        _player?.HotbarLabels ?? (IReadOnlyList<(int, ushort, string)>)[];
    public static bool IsWalking => _player?.IsWalking == true;
    /// <summary>The player's health and air (drawn above the hotbar while walking).</summary>
    public static PlayerHealth? Health => _player?.Health;
    /// <summary>Measures how long ago the player last died, for the "you died" message; null before the first death.</summary>
    public static System.Diagnostics.Stopwatch? SinceDeath { get; private set; }
    /// <summary>How many of a block the walking player carries; null while flying (unlimited).</summary>
    public static int? CarriedCount(ushort blockId) => _player is { IsWalking: true } player ? player.Inventory.Count(blockId) : null;
    public static Camera PlayerCamera = null!;
    /// <summary>The free debug camera (F1) while it is on.</summary>
    public static Camera? DebugCamera => _cameras?.Debug;
    /// <summary>Camera behind the player while third person (F5) is on; null in first person.</summary>
    public static Camera? ThirdPersonCamera => _cameras?.ThirdPerson;
    /// <summary>Last Node Editor link event for the debug UI; null while the link is off.</summary>
    public static string? NodeEditorStatus => NodeEditorSession.Active?.Status;
    /// <summary>The last node tree applied from the Node Editor this session; null when none was applied.</summary>
    public static string? LiveTree => NodeEditorSession.LiveTree;
    /// <summary>True while the terrain shows the world graph again after live trees (pause menu).</summary>
    public static bool ShowingWorldGraph => NodeEditorSession.Active?.ShowingWorldGraph == true;
    /// <summary>Makes the live tree the world graph for the next start (pause menu).</summary>
    public static bool KeepLiveTreeAsWorldGraph(GameSettings settings, string? settingsPath = null) =>
        NodeEditorSession.KeepLiveTreeAsWorldGraph(settings, settingsPath);
    /// <summary>Terrain density at the camera's block (negative = solid), for the debug UI.</summary>
    public static float? DensityHere => _density?.DensityHere;
    /// <summary>Generator density at the block under the crosshair (debug overlay); null when nothing is aimed at.</summary>
    public static float? DensityAimed => _density?.DensityAimed;
    /// <summary>Name and position of the block under the crosshair (debug overlay); null when nothing is aimed at.</summary>
    public static string? AimedBlock { get; private set; }
    private static (int X, int Y, int Z)? _aimBlock, _describedAim;
    private static ushort _describedAimId;
    /// <summary>Current rain strength in [0, 1].</summary>
    public static float RainIntensity => _weather?.Intensity ?? 0;
    /// <summary>Whether the pause menu is open: movement, block actions and time stop, the mouse is free.</summary>
    public static bool Paused { get; private set; }
    /// <summary>Whether the open pause screen is the crafting menu (E) instead of the pause menu.</summary>
    public static bool CraftingOpen { get; private set; }
    /// <summary>Recipes available with the current content (resolved when the world starts).</summary>
    public static IReadOnlyList<Recipe> Recipes { get; private set; } = [];
    /// <summary>The walking player's inventory; null while flying or outside a world.</summary>
    public static Inventory? SurvivalInventory => _player is { IsWalking: true } player ? player.Inventory : null;

    public unsafe void Enter(GL gl, IInputContext inputContext, InputManager inputManager, StateManager manager)
    {
        _gl = gl;
        _inputManager = inputManager;
        _inputManager.LockMouse();
        _manager = manager;
        Paused = false;
        CraftingOpen = false;
        bool benchmark = EdwinCraft.Diagnostics.FrameBenchmarkRun.Options != null;

        // Frame benchmarks must not read or write saved worlds.
        if (!benchmark) GameSettings.Current.SaveDirectory ??= GameSettings.DefaultSaveDirectory;
        // A saved world reopens with the map size, wrap-around and generation toggles it was created with (world.json).
        WorldManifest? savedWorld = GameSettings.Current.SaveDirectory is { } saveRoot
            ? WorldManifest.TryLoad(ChunkStore.WorldDirectory(saveRoot, GameSettings.Current.Seed, GameSettings.Current.Worldtype))
            : null;
        savedWorld?.ApplyTo(GameSettings.Current);
        _world = savedWorld ?? WorldManifest.From(GameSettings.Current);
        // Wrap-around ("planet") world: configured before any chunk coordinate of this world exists.
        // Frame benchmarks keep the bounded map so their evidence stays comparable.
        if (GameSettings.Current.WrapWorld && !benchmark) WorldWrap.Configure(GameSettings.Current.MapSize);
        else WorldWrap.Disable();
        _context = new EngineContext(new GlChunkMeshFactory(gl), settings: GameSettings.Current);
        EngineContext.SetGlobal(_context);
        var settings = _context.Settings;
        var registry = _context.BlockRegistry;
        Recipes = Crafting.Resolve(name => registry.TryGetBlockId(name, out ushort id) ? id : null);

        _terrainTexture = BlockTextureLoader.Load(_gl, registry);
        _chunkProvider = _context.ChunkProvider;

        _player = new PlayerCharacter(benchmark ? ScriptedMovementInput.StartPosition : PlayerStartPosition, _inputManager, _context.World, _context.Physics);
        PlayerCamera = _player.Camera;
        if (_context.ChunkStore is { } store && PlayerSave.TryLoad(store.Directory) is { } saved)
        {
            _player.Restore(saved);
            // Worlds saved before world.json kept the time in player.json.
            TimeOfDay = savedWorld?.TimeOfDay ?? saved.TimeOfDay ?? DayCycle.StartTime;
        }
        else TimeOfDay = savedWorld?.TimeOfDay ?? DayCycle.StartTime;
        if (benchmark) PlayerCamera.Rotate(0, -ScriptedMovementInput.StartPitchDegrees);

        SinceDeath = null;
        _player.Respawned += () => SinceDeath = System.Diagnostics.Stopwatch.StartNew();
        _playerRenderer = new Renderer(_chunkProvider);
        _playerRenderer.Setup(PlayerCamera, _gl, _terrainTexture);

        if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options is { } options)
        {
            _playerRenderer.Coverage = new();
            _benchmark = new(options, settings, $"{gl.GetStringS(StringName.Vendor)} / {gl.GetStringS(StringName.Renderer)} / {gl.GetStringS(StringName.Version)}");
            _benchmark.AttachGpuTimer(new(new EdwinCraft.Diagnostics.GlTimerQueries(gl)));
            _playerMovement = new PlayerMovement(_player, _benchmark.Input, settings);
            _inputManager.SetActionBindings(Actions.DestroyBlock, () => { });
            _inputManager.SetActionBindings(Actions.PlaceBlock, () => { });
            _inputManager.SetActionBindings(Actions.PickBlock, () => { });
            _inputManager.SetActionBindings(Actions.ToggleWalkMode, () => { });
            for (int slot = 0; slot < 9; slot++) _inputManager.SetActionBindings(Actions.HotbarSlot1 + slot, () => { });
            _inputManager.SetActionBindings(Actions.Fullscreen, () => { });
            _inputManager.SetActionBindings(Actions.Borderless, () => { });
        }
        else _playerMovement = new PlayerMovement(_player, _inputManager, settings);

        //Egui.NET
        _uiContext = new Context();
        _uiIntegration = new GameEguiIntegration(_uiContext, WindowSetup.Window, inputContext, _inputManager);

        // The requestor subscribes to player chunk changes and schedules terrain requests.
        _chunkRequestor = new ChunkRequestor(_player, _chunkProvider, settings);
        _lodRing = new LodRingRequestor(_player, _chunkProvider, settings);
        _chunkRequestor.AllChunksUnloaded += _lodRing.Invalidate;
        _resources = new(() => _chunkRequestor.Stop(TimeSpan.Zero) & _lodRing.Stop(TimeSpan.Zero), () => _context.Shutdown(TimeSpan.Zero), _playerRenderer, _terrainTexture);

        var jobContext = new JobContext(_context.TerrainGenerator, _chunkProvider, registry);
        _context.JobScheduler.Start(_context.CoreAvailability.GetCores(), jobContext);

        if (!benchmark) CreateSystems(savedWorld);

        _uiManager = new UIManager(_chunkRequestor)
        {
            Resume = TogglePause,
            ReturnToMenu = ReturnToMenu,
            ShowWorldGraph = () => NodeEditorSession.Active?.ShowWorldGraph(),
            Teleport = Teleport,
            Quit = () => WindowSetup.Window.Close()
        };

        // Request the initial chunk selection around the player.
        _player.ForceChunkUpdate();
    }

    /// <summary>Creates the feature systems of normal play and the key bindings that belong to the game itself.</summary>
    private void CreateSystems(WorldManifest? savedWorld)
    {
        var settings = _context.Settings;
        var registry = _context.BlockRegistry;
        var world = _context.World;

        _inputManager.SetActionBindings(Actions.ToggleWireframe, () => _playerRenderer.Wireframe = !_playerRenderer.Wireframe);
        _inputManager.SetActionBindings(Actions.ToggleChunkBorders, () => _playerRenderer.ChunkBorders = !_playerRenderer.ChunkBorders);
        _inputManager.SetActionBindings(Actions.ToggleMinimap, () => Minimap.Visible = !Minimap.Visible);
        _inputManager.SetActionBindings(Actions.ToggleCrafting, ToggleCrafting);
        // Escape pauses instead of closing the window; TryExit restores the close binding.
        _inputManager.SetActionBindings(Actions.Close, TogglePause);
        _inputManager.SetActionBindings(Actions.ToggleDebugUi, () => UIManager.ShowDebugUi = !UIManager.ShowDebugUi);

        _particles = new BlockParticles();
        _player.BlockBroken += (position, id) => _particles.Spawn(position, registry.Get(id, BlockDefinitionLoader.Top));
        _playerRenderer.Particles = _particles;
        _player.Wrapped += offset => _particles.Shift(offset);
        _characters = new CharacterCast(CharacterCast.LoadModels(), world, registry);

        _cameras = new CameraRig(PlayerCamera, _playerRenderer, _playerMovement, world, _inputManager);
        _systems.Add(_cameras);
        _weather = new Weather(settings, world, registry, _playerRenderer, _player,
            () => (DebugCamera ?? PlayerCamera).Position, () => TimeOfDay, () => DebugCamera != null, savedWorld?.WeatherSeconds ?? 0);
        _systems.Add(_weather);
        if (EdwinCraft.Audio.SoundPlayer.TryCreate() is { } sound)
        {
            _ambience = new Ambience(sound, settings, world, registry, _player, () => RainIntensity, () => TimeOfDay);
            _systems.Add(_ambience);
        }
        _systems.Add(new GrassRegrowth(world, registry, PlayerCamera, () => NodeEditorSession.Active?.LiveTreeApplied == true));
        _screenshots = new Screenshots(_gl, _inputManager);
        _systems.Add(_screenshots);
        _density = new DensityProbe(_context.NoiseCalculator);
        // A development tool: only when "Live-Link" was chosen in the start menu.
        if (settings.NodeEditorLink)
            _systems.Add(new NodeEditorSession(_context.NoiseCalculator, settings, _chunkProvider, _chunkRequestor, _inputManager, SavePlayer));
    }

    public unsafe void Render(double deltaTime)
    {
        if (_benchmark?.DrainGpuResults(_chunkProvider) == true)
        {
            if (_benchmark.Finished) WindowSetup.Window.Close();
            return;
        }
        long renderStart = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_benchmark != null) _playerRenderer.Coverage!.Region = _benchmark.Region(PlayerCamera);
        _fpsFrames++;
        if (_lastFrameStart != 0)
            _worstFrameSoFar = Math.Max(_worstFrameSoFar, System.Diagnostics.Stopwatch.GetElapsedTime(_lastFrameStart, renderStart).TotalMilliseconds);
        _lastFrameStart = renderStart;
        double fpsSeconds = System.Diagnostics.Stopwatch.GetElapsedTime(_fpsStart).TotalSeconds;
        if (fpsSeconds >= 1)
        {
            Fps = (float)(_fpsFrames / fpsSeconds);
            FrameMilliseconds = fpsSeconds * 1000 / _fpsFrames;
            WorstFrameMilliseconds = _worstFrameSoFar;
            _worstFrameSoFar = 0;
            _fpsFrames = 0; _fpsStart = renderStart;
        }
        _benchmark?.BeginGpuFrame();
        try
        {
            _playerRenderer.TimeOfDay = _context.Settings.DayNight ? TimeOfDay : null;
            _playerRenderer.Zoomed = _benchmark == null && !Paused && _inputManager.IsActionPressed(Actions.Zoom);
            bool sprinting = _benchmark == null && !Paused && DebugCamera == null &&
                _inputManager.IsActionPressed(Actions.Sprint) && _inputManager.IsActionPressed(Actions.Forward);
            float frameSeconds = (float)System.Diagnostics.Stopwatch.GetElapsedTime(_lastFovFrame, renderStart).TotalSeconds;
            _lastFovFrame = renderStart;
            _playerRenderer.SprintFovBlend = Renderer.EaseSprintFov(_playerRenderer.SprintFovBlend, sprinting, frameSeconds);
            if (_cameras is { } cameras)
            {
                var viewer = cameras.Viewer;
                foreach (var system in _systems) system.BeforeRender(viewer, Paused);
                _characters?.FillDraws(_playerRenderer.Characters, cameras.Debug != null || cameras.ThirdPerson != null, PlayerFeet, PlayerCamera.Front);
                var eye = viewer.Position;
                _playerRenderer.CameraInWater = _context.World.IsFluid((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z));
            }
            var window = WindowSetup.Window.FramebufferSize;
            bool retro = _context.Settings.RetroLook && _benchmark == null;
            if (retro) (_retro ??= new RetroPostProcess(_gl)).Begin(window.X, window.Y);
            var scene = RetroPostProcess.SceneSize(window.X, window.Y);
            _playerRenderer.ViewportHeight = retro ? scene.Height : window.Y;
            _playerRenderer.VertexSnapGrid = retro ? RetroPostProcess.SnapGrid(scene) : System.Numerics.Vector2.Zero;
            _playerRenderer.Clear();
            if (_benchmark == null)
            {
                var aim = _player.AimRay();
                _aimBlock = aim.Hit ? (aim.HitPosition.X, aim.HitPosition.Y, aim.HitPosition.Z) : null;
                UpdateAimedBlock();
                _playerRenderer.HighlightedBlock = aim.Hit
                    ? new System.Numerics.Vector3(aim.HitPosition.X, aim.HitPosition.Y, aim.HitPosition.Z)
                    : null;
                _playerRenderer.MiningProgress = _player.Mining.Target == _aimBlock ? _player.Mining.Progress : 0;
            }
            _playerRenderer.Render();
            if (retro) _retro!.End(window.X, window.Y);
        }
        finally { _benchmark?.EndGpuFrame(); }

        _gl.Disable(EnableCap.DepthTest);// Keep UI visible over the world; ShaderManager.Use restores depth testing next frame.

        if (_benchmark == null) _uiIntegration.Run(ctx => _uiManager.Draw(ctx));
        var size = WindowSetup.Window.FramebufferSize;
        _screenshots?.AfterFrame(size.X, size.Y);
        _benchmark?.EndFrame(deltaTime, System.Diagnostics.Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds,
            _chunkProvider, _playerRenderer.Coverage?.Resident ?? 0, _playerRenderer.Coverage?.Drawn ?? 0, _chunkRequestor.LastUpdateFailure != null, !_chunkRequestor.IsUpdating);
        if (_benchmark?.Finished == true) WindowSetup.Window.Close();
    }

    private long _lastFovFrame = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>Describes the aimed block for the overlay; the text is rebuilt only when the block or its id changes.</summary>
    private void UpdateAimedBlock()
    {
        ushort id = _aimBlock is { } a ? _context.World.GetBlockAt(a.X, a.Y, a.Z) : (ushort)0;
        if (_aimBlock == _describedAim && id == _describedAimId) return;
        _describedAim = _aimBlock; _describedAimId = id;
        AimedBlock = _aimBlock is { } b ? $"{_context.BlockRegistry.GetBlockName(id) ?? "?"} at {WorldWrap.Block(b.X)}, {b.Y}, {WorldWrap.Block(b.Z)}" : null;
    }

    public void Update(double deltaTime)
    {
        if (_benchmark?.MeasurementComplete == true) return;
        if (_benchmark == null && Paused) { _chunkProvider.RequestMeshes(); _lodRing.ReleaseCovered(); return; }
        if (_benchmark == null)
        {
            float seconds = (float)deltaTime;
            _playerMovement.MovementUpdate(deltaTime);
            _player.UpdateHeldActions(deltaTime);
            _particles?.Update(seconds);
            _characters?.Update(seconds, PlayerFeet, PlayerCamera.Front, _player.Body, _context.Settings.Npcs, _ambience is { } ambience ? ambience.PlayVoice : null);
            foreach (var system in _systems) system.Update(seconds);
            if (UIManager.ShowDebugUi) _density?.Sample((DebugCamera ?? PlayerCamera).Position, _aimBlock);
            for (int steps = _tick.Advance(deltaTime); steps > 0; steps--) FixedUpdate(_tick.StepSeconds);
        }
        else
        {
            _benchmark.Update(_playerMovement, PlayerCamera);
            // Frame benchmarks already update at a fixed 60 Hz.
            Autosave(deltaTime);
        }
        _lodRing.ReleaseCovered();
        if (_context.Settings.DayNight) TimeOfDay = DayCycle.Advance(TimeOfDay, deltaTime, _context.Settings.DayLengthSeconds);
        _chunkProvider.RequestMeshes();
    }

    private void FixedUpdate(double seconds)
    {
        foreach (var system in _systems) system.Tick(seconds);
        Autosave(seconds);
    }

    private void Autosave(double seconds)
    {
        _sinceAutosave += seconds;
        if (_context.Settings.AutosaveSeconds > 0 && _sinceAutosave >= _context.Settings.AutosaveSeconds)
        {
            _sinceAutosave = 0;
            SavePlayer();
            _chunkProvider.SaveEditedChunks();
        }
    }

    public void FramebufferResize(Vector2D<int> newSize)
    {
        _playerRenderer.FramebufferResize(newSize);
    }

    private double _sinceAutosave;
    private StateManager? _manager;

    /// <summary>Teleports to typed coordinates and resumes; false (staying paused) when the text is not "x z" or "x y z".</summary>
    private bool Teleport(string text)
    {
        if (!TeleportTarget.TryParse(text, _player.Camera.Position.Y, out var target)) return false;
        _player.Teleport(target);
        if (Paused) TogglePause();
        return true;
    }

    /// <summary>E opens the crafting menu while walking (flying has every block) and closes it again.</summary>
    private void ToggleCrafting()
    {
        if (Paused) { if (CraftingOpen) TogglePause(); return; }
        if (_benchmark != null || !_player.IsWalking) return;
        CraftingOpen = true;
        TogglePause();
    }

    private void TogglePause()
    {
        Paused = !Paused;
        if (!Paused) CraftingOpen = false;
        _player.InteractionEnabled = !Paused;
        if (Paused) _inputManager.UnlockMouse();
        else
        {
            _inputManager.LockMouse();
            _playerMovement.ResetLook();
        }
    }

    private void ReturnToMenu()
    {
        SavePlayer();
        _manager?.StateChange(new Menu());
    }

    /// <summary>Feet of the player figure: below the eyes even while flying, where there is no body.</summary>
    private static Vector3 PlayerFeet => PlayerCamera.Position - new Vector3(0, EdwinCraft.Core.PhysicsSystem.PlayerBody.EyeHeight, 0);

    /// <summary>The world being played, as world.json describes it (captured when the world starts).</summary>
    private WorldManifest _world = new();

    /// <summary>Saves the player (player.json), the world's description and clock (world.json) and every system's state.</summary>
    private void SavePlayer()
    {
        if (_player == null || NodeEditorSession.Active?.LiveTreeApplied == true || _context?.ChunkStore is not { } store) return;
        _player.CaptureSave().TrySave(store.Directory);
        (_world with { TimeOfDay = TimeOfDay, WeatherSeconds = _weather?.Seconds ?? _world.WeatherSeconds }).TrySave(store.Directory);
        foreach (var system in _systems) system.Save();
    }

    private bool _exited;
    private bool _exitStarted;

    public bool TryExit()
    {
        if (_exited) return true;
        if (!_exitStarted)
        {
            _exitStarted = true;
            Paused = false;
            CraftingOpen = false;
            _inputManager?.SetActionBindings(Actions.Close, () => WindowSetup.Window.Close());
            _benchmark?.Abort(_chunkProvider);
            _benchmark?.DisposeGpuTimer();
            _uiIntegration?.Dispose();
            _playerMovement?.Dispose();
            SavePlayer();
            _player?.Dispose();
            _characters = null;
            for (int i = _systems.Count - 1; i >= 0; i--) _systems[i].Exit();
            _systems.Clear();
            _cameras = null;
            _weather = null;
            _density = null;
            _ambience = null;
            _screenshots = null;
            _retro?.Dispose();
            _retro = null;
            AimedBlock = null; _aimBlock = _describedAim = null; _describedAimId = 0;
        }
        _exited = _resources?.TryShutdown() ?? true;
        // Chunk jobs have stopped: the menu and the next world start without wrapping.
        if (_exited) WorldWrap.Disable();
        return _exited;
    }
}
