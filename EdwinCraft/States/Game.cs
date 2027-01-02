using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Controls;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Graphics.UI.Settings;
using EdwinCraft.Input;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Systems;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Textures;
using EdwinCraft.Window;
using System.Numerics;
using Egui;
using Silk.NET.Input;
using Silk.NET.Maths;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.States;

/// <summary>
/// Owns one running world: the engine context, the player, chunk streaming, the renderer and the UI, and the ordered
/// list of feature systems (<see cref="IGameSystem"/>) that plug into its frame, tick, save and exit. Features register
/// themselves (<see cref="IGameFeature"/>), so a new one needs no change here. Frame benchmarks create no systems.
/// </summary>
public class Game : IStates, IGameHost
{
    private readonly AppSession _app;
    private readonly PendingJoin? _join;

    /// <param name="join">The server to play on; null for the player's own world.</param>
    public Game(AppSession app, PendingJoin? join = null)
    {
        _app = app;
        _join = join;
        _tick = new(app.Settings.UpdateRate > 0 ? app.Settings.UpdateRate : GameSettings.DefaultUpdateRate);
    }

    private long _fpsStart = System.Diagnostics.Stopwatch.GetTimestamp();
    private int _fpsFrames;
    private double _worstFrameSoFar;
    private long _lastFrameStart;
    private EdwinCraft.Diagnostics.FrameBenchmarkRun? _benchmark;
    private EngineContext _context = null!;
    private TextureArray? _terrainTexture;
    private GameResources? _resources;

    private Renderer _playerRenderer = null!;
    private HdrPostProcess? _hdr;
    private ChunkProvider _chunkProvider = null!;
    private ChunkRequestor _chunkRequestor = null!;
    private VisibleChunkLoader _visibleChunks = null!;
    private LodStreamer _farTerrain = null!;

    private Gpu _gpu = null!;
    private InputManager _inputManager = null!;
    private PlayerCharacter _player = null!;
    private PlayerMovement _playerMovement = null!;
    private static readonly Vector3 PlayerStartPosition = new Vector3(0, 100, 0);
    // On a planet players start this far above the ground.
    private const int StartHeight = 20;

    private UIManager _uiManager = null!;
    private PageStack? _pages; // Pages opened from the pause menu.
    private Context _uiContext = null!;
    private GameEguiIntegration _uiIntegration = null!; // Connect Egui to the Silk.NET window and input events.

    // Feature systems, in update order.
    private readonly List<IGameSystem> _systems = [];
    private GameWorld? _features; // Finds the few that Game itself needs. Null in frame benchmarks.
    private DensityProbe? _density;
    private BlockParticles? _particles;
    private CharacterCast? _characters;
    private EdwinCraft.Graphics.Passes.CharacterPass? _characterPass;

    // The frame-rate independent simulation tick (GameSettings.UpdateRate, 60 Hz). Camera, input and visuals
    // run every frame in Update; world simulation runs here, and so will syncing player movement with a server.
    private readonly FixedTick _tick;

    /// <summary>Simulation tick rate in ticks per second.</summary>
    public double TickRate => 1 / _tick.StepSeconds;

    /// <summary>What the UI shows; filled once per frame by <see cref="UpdateHud"/>.</summary>
    private readonly HudState _hud = new();
    /// <summary>Time of day and weather clock; advanced on the simulation tick, saved in world.json.</summary>
    private WorldClock _clock = null!;
    private LocalWeather _weather = null!;
    // Short message in the middle of the screen (sleeping) and when it was shown.
    private string? _notice;
    private System.Diagnostics.Stopwatch? _sinceNotice;
    private bool _paused;
    private bool _craftingOpen;
    private bool _inventoryOpen;
    private IReadOnlyList<Recipe> _recipes = [];
    private Camera _playerCamera = null!;
    private string? _aimedBlock;
    private (int X, int Y, int Z)? _aimBlock, _describedAim;
    private ushort _describedAimId;
    private float _fps;
    private double _frameMilliseconds;
    private double _worstFrameMilliseconds;
    private double _cpuMilliseconds;
    private long? _waitedBefore; // Null in the first second, which began before anything was drawn.
    private EdwinCraft.Diagnostics.GpuPartTimer? _partTimer; // Null in frame benchmarks, which measure their own way.

    /// <summary>The connection to a server; null in single player.</summary>
    private Multiplayer? Server => _features?.Multiplayer;

    /// <summary>The free debug camera (F1) while it is on.</summary>
    private Camera? DebugCamera => _features?.Find<CameraRig>()?.Debug;

    public void Enter(Gpu gpu, IInputContext inputContext, InputManager inputManager, StateManager manager)
    {
        _gpu = gpu;
        _inputManager = inputManager;
        _inputManager.LockMouse();
        _manager = manager;
        _paused = false;
        _craftingOpen = false;
        _inventoryOpen = false;
        bool benchmark = _app.Benchmark != null;
        var settings = _app.Settings;

        // Frame benchmarks must not read or write saved worlds.
        if (!benchmark) settings.SaveDirectory ??= GameSettings.DefaultSaveDirectory;
        // A saved world reopens with the map size, wrap-around and generation toggles it was created with (world.json).
        // A server has said what its world is; a file from an earlier visit does not change that.
        WorldManifest? savedWorld = _join == null && settings.SaveDirectory is { } saveRoot
            ? WorldManifest.TryLoad(ChunkStore.WorldDirectory(saveRoot, settings.Seed, settings.Worldtype))
            : null;
        // Its terrain near the border depends on the size, so an old world without the file keeps the size it had.
        if (_join == null && savedWorld is null && settings.MapSize == GameSettings.DefaultMapSize && settings.SaveDirectory is { } root &&
            Directory.Exists(ChunkStore.WorldDirectory(root, settings.Seed, settings.Worldtype)))
            settings.SetMapSize(GameSettings.LegacyMapSize);
        // New worlds have hunger, whatever the world played last had.
        settings.Hunger = true;
        settings.GiantsBreakBlocks = true;
        savedWorld?.ApplyTo(settings);
        _world = savedWorld ?? WorldManifest.From(settings);
        // Wrap-around ("planet") world: configured before any chunk coordinate of this world exists.
        // Frame benchmarks keep the bounded map so their evidence stays comparable.
        if (settings.WrapWorld && !benchmark) WorldWrap.Configure(settings.MapSize);
        else WorldWrap.Disable();
        Console.WriteLine($"[Content] {EdwinCraft.Core.Content.ContentFolders.Describe()}");
        var planet = _join != null ? _join.Planet : benchmark || PlanetStore.For(settings) is not { } planetStore ? null
            // The menu has made it; a file lost since then is made again.
            : planetStore.TryLoad() ?? planetStore.Make(null, CancellationToken.None);
        _context = new EngineContext(new ChunkMeshFactory(gpu), settings: settings, planet: planet);
        var registry = _context.BlockRegistry;
        _recipes = Crafting.Resolve(name => registry.TryGetBlockId(name, out ushort id) ? id : null);

        _terrainTexture = BlockTextureLoader.Load(_gpu, registry);
        _chunkProvider = _context.ChunkProvider;

        _player = new PlayerCharacter(benchmark ? ScriptedMovementInput.StartPosition : planet is null ? PlayerStartPosition : StartOn(planet), _inputManager, _context.World, _context.Physics, _context.Rules);
        _player.CanFly = settings.CanFly || benchmark;
        _player.Health.Difficulty = settings.Difficulty;
        _player.Health.Hunger = settings.Hunger;
        _playerCamera = _player.Camera;
        float startTime = savedWorld?.TimeOfDay ?? DayCycle.StartTime;
        if (_context.ChunkStore is { } store && PlayerSave.TryLoad(store.Directory) is { } saved)
        {
            _player.Restore(saved);
            // Worlds saved before world.json kept the time in player.json.
            startTime = savedWorld?.TimeOfDay ?? saved.TimeOfDay ?? DayCycle.StartTime;
        }
        _clock = new WorldClock(settings, startTime, savedWorld?.WeatherSeconds ?? 0);
        _weather = new LocalWeather(_clock, planet is null ? null : new PlanetWeather(planet));
        if (benchmark) _playerCamera.Rotate(0, -_app.Benchmark!.PitchDegrees);

        _player.CraftingStations = _recipes.Where(r => r.Station != 0).Select(r => r.Station).ToHashSet();
        _player.StationUsed += ToggleCrafting;

        _notice = null;
        _player.Slept += OnSlept;
        _player.ToolBroke += OnToolBroke;
        _player.TooHard += OnTooHard;
        _playerRenderer = new Renderer(_chunkProvider);
        _playerRenderer.Setup(_playerCamera, _gpu, _terrainTexture, registry, _context.TerrainGenerator.Current, _context.TerrainGenerator.Meadows);

        if (_app.Benchmark is { } options)
        {
            _playerRenderer.Coverage = new();
            _benchmark = new(options, settings, _context.CoreAvailability.GetCores(), gpu.Device.Description);
            _benchmark.AttachGpuTimer(new(new EdwinCraft.Diagnostics.TimerQueries(gpu)));
            _playerMovement = new PlayerMovement(_player, _benchmark.Input, settings);
            _inputManager.SetActionBindings(Actions.DestroyBlock, () => { });
            _inputManager.SetActionBindings(Actions.PlaceBlock, () => { });
            _inputManager.SetActionBindings(Actions.PickBlock, () => { });
            _inputManager.SetActionBindings(Actions.ToggleWalkMode, () => { });
            for (int slot = 0; slot < 9; slot++) _inputManager.SetActionBindings(Actions.HotbarSlot1 + slot, () => { });
            _inputManager.SetActionBindings(Actions.Fullscreen, () => { });
            _inputManager.SetActionBindings(Actions.Borderless, () => { });
        }
        else
        {
            _playerMovement = new PlayerMovement(_player, _inputManager, settings);
            _playerRenderer.PartTimer = _partTimer = new(new TimeStamps(gpu, EdwinCraft.Diagnostics.GpuPartTimer.Slots), () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
        }

        //Egui.NET
        _uiContext = new Context();
        UiTheme.Apply(_uiContext);
        LanguageFonts.Add(_uiContext, EdwinCraft.Core.Content.UiText.Language);
        _uiIntegration = new GameEguiIntegration(gpu, _uiContext, _app.Window, inputContext, _inputManager);

        // The requestor subscribes to player chunk changes and schedules terrain requests.
        _visibleChunks = new VisibleChunkLoader(_chunkProvider, _chunkProvider, registry.ViewTable());
        _chunkRequestor = new ChunkRequestor(_player, _visibleChunks, settings);
        _farTerrain = new LodStreamer(_chunkProvider, settings, _context.TerrainGenerator.Deep is not null);
        _chunkRequestor.AllChunksUnloaded += _farTerrain.Forget;
        _playerRenderer.FarTerrain = _farTerrain;
        _resources = new(() => _chunkRequestor.Stop(TimeSpan.Zero) & _visibleChunks.Stop(TimeSpan.Zero), () => _context.Shutdown(TimeSpan.Zero), _playerRenderer, _terrainTexture);

        // Making the planet leaves gaps of some 250 MB between what stays, and chunks loaded into them would keep them open.
        if (planet != null) _spareMemory.GiveBack();

        var jobContext = new JobContext(_context.TerrainGenerator, _chunkProvider, registry);
        _context.JobScheduler.Start(_context.CoreAvailability.GetCores(), jobContext);

        if (!benchmark) CreateSystems(savedWorld);

        _pages = new PageStack(_inputManager);
        var pauseMenu = new PauseMenu(_hud, settings)
        {
            OpenGoals = () => OpenGoals(),
            OpenPlaces = () => OpenPlaces(),
            OpenControls = () => _pages.Open(new ControlsPage(_inputManager.Bindings, settings)),
            OpenSettings = () => _pages.Open(SettingsPage.ForGame(settings, ownWorld: Server == null, () => EdwinCraft.Core.Content.ContentFolders.Outdated = true)),
            KeepLiveTreeAsWorldGraph = () => _features?.Find<NodeEditorSession>()?.KeepLiveTreeAsWorldGraph(),
            Resume = TogglePause,
            ReturnToMenu = () => ReturnToMenu(),
            ShowWorldGraph = () => _features?.Find<NodeEditorSession>()?.ShowWorldGraph(),
            Teleport = settings.CanFly ? Teleport : null,
            // On a server the difficulty is not one player's choice.
            SetDifficulty = Server == null ? difficulty => settings.Difficulty = _player.Health.Difficulty = difficulty : null,
            Quit = () => _app.Window.Close(),
            FromFeatures = _features?.PauseEntries ?? []
        };
        _uiManager = new UIManager(_context, _chunkRequestor, _hud, _inputManager.Bindings, _pages, pauseMenu,
            new HotbarActions(_player.SelectSlot, block => _player.Choose(block), () => _inputManager.IsShiftHeld, () => _inputManager.IsControlHeld,
                () => _player.ToDrop.Enqueue((_player.Inventory.TakeHand(), true))), _app.Overlays, time => _clock.TimeOfDay = time, _features?.Display);

        // Request the initial chunk selection around the player.
        LookAround();
        _player.ForceChunkUpdate();
    }

    private Vector3 StartOn(PlanetAtlas planet)
    {
        var (x, y, z) = _context.TerrainGenerator.StartOn(planet);
        return new(x + 0.5f, y + StartHeight, z + 0.5f);
    }

    /// <summary>Creates the feature systems of normal play and the key bindings that belong to the game itself.</summary>
    private void CreateSystems(WorldManifest? savedWorld)
    {
        var settings = _context.Settings;
        var registry = _context.BlockRegistry;
        var world = _context.World;

        _inputManager.SetActionBindings(Actions.ToggleWireframe, () => _playerRenderer.Wireframe = !_playerRenderer.Wireframe);
        _inputManager.SetActionBindings(Actions.ToggleChunkBorders, () => _playerRenderer.ChunkBorders = !_playerRenderer.ChunkBorders);
        _inputManager.SetActionBindings(Actions.ToggleLodColors, () => _playerRenderer.LodColors = !_playerRenderer.LodColors);
        _inputManager.SetActionBindings(Actions.ToggleCrafting, ToggleCrafting);
        _inputManager.SetActionBindings(Actions.OpenChat, OpenChat);
        _inputManager.SetActionBindings(Actions.ToggleInventory, ToggleInventory);
        _inputManager.SetActionBindings(Actions.ToggleGoals, () => OpenFromGame(OpenGoals));
        _inputManager.SetActionBindings(Actions.TogglePlaces, () => OpenFromGame(OpenPlaces));
        // Escape pauses instead of closing the window; TryExit restores the close binding.
        _inputManager.SetActionBindings(Actions.Close, TogglePause);
        _inputManager.SetActionBindings(Actions.ToggleDebugUi, () => _app.Overlays.Debug = !_app.Overlays.Debug);

        _particles = new BlockParticles();
        _player.BlockBroken += (position, id) => _particles.Spawn(position, registry.Get(id, BlockDefinitionLoader.Top));
        _playerRenderer.AddPass(new EdwinCraft.Graphics.Passes.ParticlePass(_gpu, _particles));
        _characterPass = new EdwinCraft.Graphics.Passes.CharacterPass(_gpu);
        _playerRenderer.AddPass(_characterPass);
        _playerRenderer.AddPass(new EdwinCraft.Graphics.Passes.CarriedBlockPass(_gpu, _characterPass.Draws, registry));
        _player.Wrapped += offset => _particles.Shift(offset);
        var biomes = _context.TerrainGenerator.Biomes;
        Func<int, int, EdwinCraft.Core.Terrain.Generation.Biome>? biomeAt = settings.Biomes
            ? biomes.At : null;
        _characters = new CharacterCast(CharacterModel.LoadContent(), world, registry, biomeAt,
            () => DayCycle.Nightness(_clock.Daylight) > 0.5f,
            _context.TerrainGenerator.Structures is { } structures ? structures.ResidencesNear : null,
            place => _weather.RainAt(place) > LocalWeather.Noticed && biomes.PrecipitationAt(place) != EdwinCraft.Core.Common.PrecipitationKind.None,
            () => _clock.TimeOfDay, biomes.Climate is { } climate ? climate.ValuesAt : null);

        _characters.PlayerHolds = () => _player.SelectedBlockId;
        _density = new DensityProbe(_context.NoiseCalculator, _context.Settings.PlanetMap ? _context.TerrainGenerator : null);
        _player.Died = OnDied;

        _features = new GameWorld(_systems)
        {
            Host = this, Join = _join, Window = _app.Window, Gpu = _gpu, Engine = _context, Player = _player, Movement = _playerMovement, Renderer = _playerRenderer, Input = _inputManager,
            Clock = _clock, Weather = _weather, Particles = _particles, Characters = _characters, Chunks = _chunkRequestor, BiomeAt = biomeAt
        };
        var mods = EdwinCraft.Core.Content.ContentFolders.Mods;
        foreach (var feature in GameFeature.Without(GameFeature.All(mods), mods.RemovedFeatures, text => Console.Error.WriteLine($"[Mods] {text}")))
            if (feature.CreateFor(_features) is { } system) _systems.Add(system);
    }

    public unsafe void Render(double deltaTime)
    {
        if (_benchmark?.DrainGpuResults(_chunkProvider) == true)
        {
            if (_benchmark.Finished) _app.Window.Close();
            return;
        }
        long renderStart = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_benchmark != null) _playerRenderer.Coverage!.Region = _benchmark.Region(_playerCamera);
        _fpsFrames++;
        if (_lastFrameStart != 0)
            _worstFrameSoFar = Math.Max(_worstFrameSoFar, System.Diagnostics.Stopwatch.GetElapsedTime(_lastFrameStart, renderStart).TotalMilliseconds);
        _lastFrameStart = renderStart;
        double fpsSeconds = System.Diagnostics.Stopwatch.GetElapsedTime(_fpsStart).TotalSeconds;
        if (fpsSeconds >= 1)
        {
            _fps = (float)(_fpsFrames / fpsSeconds);
            _frameMilliseconds = fpsSeconds * 1000 / _fpsFrames;
            long waited = _gpu.WaitedTicks + (_app.WindowSetup.Pacer?.WaitedTicks ?? 0);
            _cpuMilliseconds = _waitedBefore is not { } before ? 0 : _frameMilliseconds - (waited - before) * 1000d / System.Diagnostics.Stopwatch.Frequency / _fpsFrames;
            _waitedBefore = waited;
            _worstFrameMilliseconds = _worstFrameSoFar;
            _worstFrameSoFar = 0;
            _fpsFrames = 0; _fpsStart = renderStart;
        }
        _benchmark?.BeginGpuFrame();
        _partTimer?.BeginFrame(wanted: _app.Overlays.Debug || _context.Settings.PerformanceTips);
        try
        {
            _playerRenderer.TimeOfDay = _context.Settings.DayNight ? _clock.TimeOfDay : null;
            _playerRenderer.MoonPhase = DayCycle.MoonPhase(_clock.WeatherSeconds, _context.Settings.DayLengthSeconds);
            _playerRenderer.Zoomed = _benchmark == null && !_paused && _inputManager.IsActionPressed(Actions.Zoom);
            bool sprinting = _benchmark == null && !_paused && DebugCamera == null &&
                _inputManager.IsActionPressed(Actions.Sprint) && _inputManager.IsActionPressed(Actions.Forward);
            float frameSeconds = (float)System.Diagnostics.Stopwatch.GetElapsedTime(_lastFovFrame, renderStart).TotalSeconds;
            _lastFovFrame = renderStart;
            _playerRenderer.SprintFovBlend = Renderer.EaseSprintFov(_playerRenderer.SprintFovBlend, sprinting, frameSeconds);
            if (_features?.Find<CameraRig>() is { } cameras)
            {
                var viewer = cameras.Viewer;
                using (_gpu.Measure("Prepare features"))
                    foreach (var system in _systems)
                        using (_gpu.Measure(system.GetType().Name)) system.BeforeRender(viewer, _paused);
                if (_characterPass != null) _characters?.FillDraws(_characterPass.Draws, cameras.Debug != null || cameras.ThirdPerson != null, PlayerFeet, _playerCamera.Front, (float)_tick.Alpha);
                var eye = viewer.Position;
                var (ex, ey, ez) = ((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z));
                _playerRenderer.CameraInWater = _context.World.IsFluid(ex, ey, ez);
                ushort lava = _context.BlockRegistry.GetRoleBlock(BlockRoles.Lava);
                _playerRenderer.CameraInLava = lava != 0 && _context.World.GetBlockAt(ex, ey, ez) == lava;
            }
            (_hdr ??= new HdrPostProcess(_gpu)).Begin(_context.Settings.RenderScale);
            _playerRenderer.Clear();
            if (_benchmark == null)
            {
                var aim = _player.AimRay();
                _aimBlock = aim.Hit ? (aim.HitPosition.X, aim.HitPosition.Y, aim.HitPosition.Z) : null;
                var target = _player.AimedTarget();
                UpdateAimedBlock(target);
                // A tree or character in front of the block takes the aim: no block outline then.
                _playerRenderer.HighlightedBlock = aim.Hit && target == null
                    ? new System.Numerics.Vector3(aim.HitPosition.X, aim.HitPosition.Y, aim.HitPosition.Z)
                    : null;
                _playerRenderer.HighlightedShape = _context.World.ShapeAt(aim.HitPosition.X, aim.HitPosition.Y, aim.HitPosition.Z);
                _playerRenderer.MiningProgress = _player.Mining.Target == _aimBlock ? _player.Mining.Progress : 0;
            }
            _playerRenderer.Render();
            _hdr.End(_context.Settings.Glow);
        }
        finally { _benchmark?.EndGpuFrame(); }

        if (_benchmark == null)
        {
            UpdateHud();
            using (_gpu.Measure("UI")) _uiIntegration.Run(ctx => _uiManager.Draw(ctx), _context.Settings.UiSize);
            _partTimer?.Stop(EdwinCraft.Diagnostics.GpuPart.Frame);
            _inputManager.TypingText = _paused && _uiContext.TextEditFocused;
        }
        foreach (var system in _systems) system.AfterFrame();
        _benchmark?.DrawWork(_playerRenderer.Coverage!.Commands, _playerRenderer.Coverage.Faces);
        _benchmark?.EndFrame(deltaTime, System.Diagnostics.Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds,
            _chunkProvider, _playerRenderer.Coverage?.Resident ?? 0, _playerRenderer.Coverage?.Drawn ?? 0, _chunkRequestor.LastUpdateFailure != null, !_chunkRequestor.IsUpdating && _playerRenderer.FarTerrainSettled);
        if (_benchmark?.Finished == true) _app.Window.Close();
    }

    // Chunks load where the player could see them from here. The debug camera shows what is loaded for the player.
    private void LookAround()
    {
        var eye = _playerCamera.Position;
        _visibleChunks.LookFrom((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z));
    }

    private long _lastFovFrame = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>Copies what the UI shows into <see cref="_hud"/>.</summary>
    private void UpdateHud()
    {
        var hud = _hud;
        hud.Fps = _fps;
        hud.FrameMilliseconds = _frameMilliseconds;
        hud.WorstFrameMilliseconds = _worstFrameMilliseconds;
        hud.CpuMilliseconds = _cpuMilliseconds;
        hud.GpuTimes = _partTimer?.Latest;
        hud.HasPlayer = true;
        hud.PlayerPosition = _playerCamera.Position;
        hud.PlayerFront = _playerCamera.Front;
        hud.PlayerChunk = _playerCamera.GetChunkCoord(_playerCamera.Position);
        hud.IsWalking = _player.IsWalking;
        hud.Health = _player.Health;
        hud.Notice = _notice;
        hud.SecondsSinceNotice = _sinceNotice?.Elapsed.TotalSeconds;
        hud.Inventory = _player.IsWalking ? _player.Inventory : null;
        hud.SelectedBlockName = _player.SelectedBlockName;
        hud.SelectedBlockId = _player.SelectedBlockId;
        hud.SelectedSlot = _player.SelectedSlot;
        hud.Hotbar = _player.HotbarLabels;
        hud.Tools = _player.IsWalking ? Toolbox.Best(_player.Inventory, _context.BlockRegistry) : [];
        hud.ToolInUse = _player.ToolInUse;
        hud.ToolWear = _player.ToolWear;
        hud.Recipes = _recipes;
        hud.Paused = _paused;
        hud.CraftingOpen = _craftingOpen;
        hud.InventoryOpen = _inventoryOpen;
        hud.Choices = _player.Choices;
        hud.TimeOfDay = _clock.TimeOfDay;
        hud.RainIntensity = _weather.RainAt(_playerCamera.Position);
        hud.AimedBlock = _aimedBlock;
        hud.DensityHere = _density?.DensityHere;
        hud.DensityAimed = _density?.DensityAimed;
        hud.ShowPlayers = _inputManager.IsActionPressed(Actions.ShowPlayers);
        foreach (var system in _systems) system.FillHud(hud);
    }

    /// <summary>Describes the aimed block for the overlay; the text is rebuilt only when the block or its id changes.</summary>
    private void UpdateAimedBlock(Player.AimHit? target)
    {
        // A tree or character in front of the block is described instead (its label is built when aimed at).
        if (target is { Label: { } label })
        {
            _aimedBlock = label;
            _describedAim = null; _describedAimId = ushort.MaxValue;
            return;
        }
        ushort id = _aimBlock is { } a ? _context.World.GetBlockAt(a.X, a.Y, a.Z) : (ushort)0;
        if (_aimBlock == _describedAim && id == _describedAimId) return;
        _describedAim = _aimBlock; _describedAimId = id;
        _aimedBlock = _aimBlock is { } b ? $"{_context.BlockRegistry.GetBlockName(id) ?? "?"} at {WorldWrap.Block(b.X)}, {b.Y}, {WorldWrap.Block(b.Z)}" : null;
    }

    public void Update(double deltaTime)
    {
        if (_benchmark?.MeasurementComplete == true) return;
        _played = true;
        // A server does not wait for someone with a menu open: the player stands still and the world goes on.
        bool held = _paused && Server is { Connected: true };
        if (_benchmark == null && _paused && !held)
        {
            foreach (var system in _systems) system.WhilePaused(deltaTime);
            _playerRenderer.UpdateFarTerrain();
            LookAround();
            _chunkProvider.RequestMeshes();
            return;
        }
        if (_benchmark == null)
        {
            float seconds = (float)deltaTime;
            if (held) _playerMovement.Hold();
            else
            {
                _playerMovement.MovementUpdate(deltaTime);
                _player.Health.Hunger = _context.Settings.Hunger;
                _player.UpdateHeldActions(deltaTime);
            }
            _particles?.Update(seconds, _context.World.IsSolidForMovement, _context.World.IsFluid);
            _characters?.Update(seconds, PlayerFeet, _playerCamera.Front, _player.Body);
            foreach (var system in _systems) system.Update(seconds);
            if (_app.Overlays.Debug) _density?.Sample((DebugCamera ?? _playerCamera).Position, _aimBlock);
            for (int steps = _tick.Advance(deltaTime); steps > 0; steps--) FixedUpdate(_tick.StepSeconds);
        }
        else
        {
            _benchmark.Update(_playerMovement, _playerCamera);
            _clock.Tick(deltaTime);
            // Frame benchmarks already update at a fixed 60 Hz.
            Autosave(deltaTime);
        }
        _playerRenderer.UpdateFarTerrain();
        LookAround();
        _chunkProvider.RequestMeshes();
        if (_benchmark == null) _spareMemory.Update(deltaTime, busy: _chunkRequestor.IsUpdating || !_playerRenderer.FarTerrainSettled || !_chunkProvider.AllRest);
    }

    private void FixedUpdate(double seconds)
    {
        // World simulation: clocks, NPCs and every system's Tick (block rules).
        _clock.Tick(seconds);
        _characters?.Tick((float)seconds, PlayerFeet, _context.Settings.Npcs, _features?.Find<Ambience>() is { } ambience ? ambience.PlayVoice : null);
        foreach (var system in _systems) system.Tick(seconds);
        Autosave(seconds);
    }

    private void Autosave(double seconds)
    {
        _sinceAutosave += seconds;
        if (_context.Settings.AutosaveSeconds > 0 && _sinceAutosave >= _context.Settings.AutosaveSeconds)
        {
            _sinceAutosave = 0;
            if (_context.ChunkStore is { } store) SafeFile.WriteLater(store.Enqueue, SaveState);
            _chunkProvider.SaveEditedChunks();
        }
    }

    public void SaveAfterError()
    {
        // While the world was still opening, the player could stand in the wrong place; while it closed, all was saved.
        if (!_played || _exitStarted) return;
        SavePlayer();
        _chunkProvider.SaveEditedChunks();
        _context.ChunkStore?.Flush();
    }

    public void FramebufferResize(Vector2D<int> newSize)
    {
        _playerRenderer.FramebufferResize(newSize);
    }

    private readonly SpareMemory _spareMemory = new();
    private double _sinceAutosave;
    private bool _played;
    private StateManager? _manager;

    /// <summary>Teleports to typed coordinates and resumes; false (staying paused) when the text is not "x z" or "x y z".</summary>
    private bool Teleport(string text)
    {
        if (!TeleportTarget.TryParse(text, _player.Camera.Position.Y, out var target)) return false;
        _player.Teleport(target);
        Resume();
        return true;
    }

    /// <summary>
    /// A bed was used: the respawn point is already set; at night (with the day-night cycle on) the clock skips to the
    /// next morning (<see cref="EdwinCraft.Core.Rules.Sleep"/>).
    /// </summary>
    private void OnSlept()
    {
        bool night = _context.Settings.DayNight && EdwinCraft.Core.Rules.Sleep.CanSleep(_clock.TimeOfDay);
        // On a server the clock belongs to everyone: it skips the night when all players sleep.
        bool asked = night && Server?.Sleep() == true;
        if (night && !asked) _clock.TimeOfDay = EdwinCraft.Core.Rules.Sleep.TimeAfterSleeping(_clock.TimeOfDay);
        ShowNotice(EdwinCraft.Core.Content.UiText.T(asked && Server!.HasOthers ? "hud.sleep_waiting" : night ? "hud.slept" : "hud.spawn_set"));
    }

    public void ShowNotice(string text)
    {
        _notice = text;
        _sinceNotice = System.Diagnostics.Stopwatch.StartNew();
    }

    public bool TryShowNotice(string text)
    {
        if (_sinceNotice?.Elapsed.TotalSeconds < HudState.NoticeSeconds) return false;
        ShowNotice(text);
        return true;
    }

    private void OnToolBroke(Tool tool)
    {
        _features?.PlaySound(_player.Camera.Position + _player.Camera.Front, "branch_snap");
        ShowNotice(EdwinCraft.Core.Content.UiText.T("hud.tool_broke", _context.BlockRegistry.GetDisplayName(tool.Id)));
    }

    private void OnTooHard(ushort block)
    {
        string name = _context.BlockRegistry.GetDisplayName(block);
        ShowNotice(Toolbox.Needed(block, _context.BlockRegistry) is { } tool
            ? EdwinCraft.Core.Content.UiText.T("hud.too_hard", name, _context.BlockRegistry.GetDisplayName(tool.Id))
            : EdwinCraft.Core.Content.UiText.T("hud.too_hard_for_all", name));
    }

    /// <summary>E opens the crafting menu while walking (flying has every block) and closes it again.</summary>
    private void ToggleCrafting()
    {
        if (_craftingOpen || _systems.Exists(system => system.HasMenu)) { TogglePause(); return; }
        if (_benchmark != null || !_player.IsWalking || _paused && !_inventoryOpen) return;
        _craftingOpen = true;
        _player.Inventory.PutAway();
        var eye = _playerCamera.Position;
        _hud.Stations = Crafting.StationsNear((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z), _recipes, _context.World.GetBlockAt);
        _inventoryOpen = false;
        Pause();
    }

    /// <summary>I opens the inventory, from the game or from the crafting menu, and closes it or an open chest.</summary>
    private void ToggleInventory()
    {
        if (_inventoryOpen || _systems.Exists(system => system.HasMenu)) { TogglePause(); return; }
        if (_benchmark != null || _paused && !_craftingOpen) return;
        _inventoryOpen = true;
        _craftingOpen = false;
        Pause();
    }

    private void OpenChat()
    {
        if (_paused || _features?.Find<Chat>() is not { } chat) return;
        chat.Open();
        TogglePause();
    }

    /// <summary>Closes whatever is open and shows why the player died; they respawn when that page is closed, also by leaving the game.</summary>
    private void OnDied()
    {
        _features?.Find<PlaceKeeper>()?.Died(PlayerFeet);
        _pages?.CloseAll();
        Resume();
        TogglePause();
        _pages?.Open(new DeathPage(_player.Health.LastCause, _features?.Find<ProgressTracker>()?.Progress.Stats.SecondsAlive ?? 0, _player.WakesAtBed, () =>
        {
            _player.Respawn();
            Resume();
        }, () =>
        {
            _pages.CloseAll();
            ReturnToMenu();
        }));
    }

    /// <summary>A key opens a page from the game, which goes on once the page is closed.</summary>
    private void OpenFromGame(Action<Action?> open)
    {
        if (_paused) return;
        TogglePause();
        open(Resume);
    }

    private void OpenPlaces(Action? closed = null)
    {
        if (_features?.Find<PlaceKeeper>() is { } keeper) _pages?.Open(new PlacesPage(keeper.Places, PlayerFeet, _inputManager.Bindings, _player.CanFly ? TravelTo : null, closed));
    }

    private void TravelTo(Place place)
    {
        _player.Teleport(new Vector3(place.X + 0.5f, place.Y + EdwinCraft.Core.PhysicsSystem.PlayerBody.EyeHeight, place.Z + 0.5f));
        _pages?.CloseAll();
        Resume();
    }

    private void OpenGoals(Action? closed = null)
    {
        if (_features?.Find<ProgressTracker>() is { } tracker) _pages?.Open(new GoalsPage(tracker.Progress, _player.Inventory, _inputManager.Bindings, _player.CanFly, closed));
    }

    public bool Paused => _paused;

    public void Pause()
    {
        if (!_paused) TogglePause();
    }

    public void Resume()
    {
        if (_paused) TogglePause();
    }

    public void ShowPage(IUiPage page)
    {
        // One that was opened from a menu goes back to it.
        bool resume = !_paused;
        Pause();
        _pages?.Open(new FeaturePage(page, _features?.Running, () => { if (resume) Resume(); }));
    }

    private void TogglePause()
    {
        _paused = !_paused;
        if (!_paused)
        {
            _craftingOpen = false;
            _inventoryOpen = false;
            foreach (var system in _systems) system.CloseMenu();
            _player.Inventory.PutAway();
        }
        _player.InteractionEnabled = !_paused;
        if (_paused) _inputManager.UnlockMouse();
        else
        {
            _inputManager.LockMouse();
            _playerMovement.ResetLook();
        }
    }

    public void ReturnToMenu(LostConnection? lost = null)
    {
        SavePlayer();
        _manager?.StateChange(new Menu(_app, lost));
    }

    /// <summary>Feet of the player figure: below the eyes even while flying, where there is no body.</summary>
    private Vector3 PlayerFeet => _playerCamera.Position - new Vector3(0, EdwinCraft.Core.PhysicsSystem.PlayerBody.EyeHeight, 0);

    /// <summary>The world being played, as world.json describes it (captured when the world starts).</summary>
    private WorldManifest _world = new();

    /// <summary>Saves the player (player.json), the world's description and clock (world.json) and every system's state.</summary>
    public void SavePlayer()
    {
        // An autosave may still be writing the same files.
        _context?.ChunkStore?.Flush();
        SaveState();
    }

    private void SaveState()
    {
        if (_player == null || _features?.ShowsLiveTree == true || _context?.ChunkStore is not { } store) return;
        _player.CaptureSave().TrySave(store.Directory);
        (_world with { Hunger = _context.Settings.Hunger, GiantsBreakBlocks = _context.Settings.GiantsBreakBlocks, Difficulty = _context.Settings.Difficulty, TimeOfDay = _clock.TimeOfDay, WeatherSeconds = _clock.WeatherSeconds }).TrySave(store.Directory);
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
            _paused = false;
            _craftingOpen = false;
            _inventoryOpen = false;
            if (_inputManager != null) _inputManager.TypingText = false;
            _pages?.CloseAll();
            _inputManager?.SetActionBindings(Actions.Close, () => _app.Window.Close());
            _benchmark?.Abort(_chunkProvider);
            _benchmark?.DisposeGpuTimer();
            _partTimer?.Dispose();
            _partTimer = null;
            _uiIntegration?.Dispose();
            _playerMovement?.Dispose();
            SavePlayer();
            _player?.Dispose();
            _characters = null;
            _characterPass = null;
            for (int i = _systems.Count - 1; i >= 0; i--) _systems[i].Exit();
            _systems.Clear();
            _features?.ReleaseKeys();
            _features = null;
            _density = null;
            _hdr?.Dispose();
            _hdr = null;
            _aimedBlock = null; _aimBlock = _describedAim = null; _describedAimId = 0;
        }
        _exited = _resources?.TryShutdown() ?? true;
        // Chunk jobs have stopped: the menu and the next world start without wrapping.
        if (_exited) WorldWrap.Disable();
        return _exited;
    }
}
