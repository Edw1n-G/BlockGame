using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Terrain.NodeEditor;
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

/// <summary>Owns the gameplay update/render loop and its window-bound resources.</summary>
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
    private static TerrainGenerator _terrainGenerator = null!;
    private static ChunkProvider _chunkProvider = null!;
    private static ChunkRequestor _chunkRequestor = null!;
    private static LodRingRequestor _lodRing = null!;
    public static float Fps = 0;
    
    private static GL _gl = null!;
    
    // Input
    private static InputManager _inputManager = null!;

    private static PlayerCharacter _player = null!;
    /// <summary>Current time of day (see <see cref="DayCycle"/>).</summary>
    public static float TimeOfDay { get; internal set; } = DayCycle.StartTime;
    /// <summary>Selected placement block for the UI overlay.</summary>
    public static string SelectedBlockName => _player?.SelectedBlockName ?? "";
    /// <summary>Last Node Editor link event for the debug UI; null while the link is off.</summary>
    public static string? NodeEditorStatus { get; private set; }
    /// <summary>Terrain density at the camera's block (negative = solid), for the debug UI.</summary>
    public static float? DensityHere { get; private set; }
    private static (int X, int Y, int Z)? _densityBlock;
    /// <summary>Name and position of the block under the crosshair (debug overlay); null when nothing is aimed at.</summary>
    public static string? AimedBlock { get; private set; }
    /// <summary>Generator density at the block under the crosshair (debug overlay); null when nothing is aimed at.</summary>
    public static float? DensityAimed { get; private set; }
    private static (int X, int Y, int Z)? _aimBlock, _densityAimBlock, _describedAim;
    private static ushort _describedAimId;
    private static string? _densityTree;
    public static ushort SelectedBlockId => _player?.SelectedBlockId ?? 0;
    /// <summary>The player's hotbar slots (key, block, label); empty outside a world.</summary>
    public static IReadOnlyList<(int Key, ushort BlockId, string Label)> HotbarLabels =>
        _player?.HotbarLabels ?? (IReadOnlyList<(int, ushort, string)>)[];
    public static bool IsWalking => _player?.IsWalking == true;
    /// <summary>The player's health and air (drawn above the hotbar while walking).</summary>
    public static EdwinCraft.Core.Player.PlayerHealth? Health => _player?.Health;
    /// <summary>Measures how long ago the player last died, for the "you died" message; null before the first death.</summary>
    public static System.Diagnostics.Stopwatch? SinceDeath { get; private set; }
    /// <summary>How many of a block the walking player carries; null while flying (unlimited).</summary>
    public static int? CarriedCount(ushort blockId) => _player is { IsWalking: true } player ? player.Inventory.Count(blockId) : null;
    private static PlayerMovement _playerMovement = null!;
    public static Camera PlayerCamera = null!;
    public static Camera? DebugCamera = null!;
    private static readonly Vector3 PlayerStartPosition = new Vector3(0, 100, 0);
    
    private static UIManager _uiManager = null!;
    private static Context _uiContext = null!;
    private static GameEguiIntegration _uiIntegration = null!; // Connect Egui to the Silk.NET window and input events.
    
    public unsafe void Enter(GL gl, IInputContext inputContext, InputManager inputManager, StateManager manager)
    {   
        _gl = gl;
        _inputManager = inputManager;
        _inputManager.LockMouse();
        _manager = manager;
        Paused = false;
        CraftingOpen = false;
        var blocks = global::EdwinCraft.Core.Blocks.BlockDefinitionLoader.Current;
        Recipes = global::EdwinCraft.Core.Player.Crafting.Resolve(name => blocks.TryGetBlockId(name, out ushort id) ? id : null);
        if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null)
        {
            _inputManager.SetActionBindings(Actions.ToggleDebugCamera, ToggleDebugCamera);
            _inputManager.SetActionBindings(Actions.ToggleThirdPerson, ToggleThirdPerson);
            _inputManager.SetActionBindings(Actions.ToggleWireframe, () => _playerRenderer.Wireframe = !_playerRenderer.Wireframe);
            _inputManager.SetActionBindings(Actions.ToggleChunkBorders, () => _playerRenderer.ChunkBorders = !_playerRenderer.ChunkBorders);
            _inputManager.SetActionBindings(Actions.ToggleMinimap, () => Minimap.Visible = !Minimap.Visible);
            _inputManager.SetActionBindings(Actions.ToggleCrafting, ToggleCrafting);
            // Escape pauses instead of closing the window; TryExit restores the close binding.
            _inputManager.SetActionBindings(Actions.Close, TogglePause);
            _inputManager.SetActionBindings(Actions.Screenshot, () => _screenshotRequested = true);
            _inputManager.SetActionBindings(Actions.ToggleDebugUi, () => UIManager.ShowDebugUi = !UIManager.ShowDebugUi);
            _inputManager.SetActionBindings(Actions.SendToNodeEditor, SendTreeToNodeEditor);
            _inputManager.SetActionBindings(Actions.StartNodeEditor, StartNodeEditor);
            _inputManager.SetActionBindings(Actions.CopyNodeTree, CopyNodeTree);
        }

        // Frame benchmarks must not read or write saved worlds.
        if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null)
            GameSettings.Current.SaveDirectory ??= GameSettings.DefaultSaveDirectory;
        // A saved world reopens with the map size, wrap-around and generation toggles it was created with (world.json).
        WorldManifest? savedWorld = GameSettings.Current.SaveDirectory is { } saveRoot
            ? WorldManifest.TryLoad(ChunkStore.WorldDirectory(saveRoot, GameSettings.Current.Seed, GameSettings.Current.Worldtype))
            : null;
        savedWorld?.ApplyTo(GameSettings.Current);
        _world = savedWorld ?? WorldManifest.From(GameSettings.Current);
        // Wrap-around ("planet") world: configured before any chunk coordinate of this world exists.
        // Frame benchmarks keep the bounded map so their evidence stays comparable.
        if (GameSettings.Current.WrapWorld && EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null)
            WorldWrap.Configure(GameSettings.Current.MapSize);
        else WorldWrap.Disable();
        _context = new EngineContext(new GlChunkMeshFactory(gl), settings: GameSettings.Current);
        EngineContext.SetGlobal(_context);
        
        _terrainTexture = BlockTextureLoader.Load(_gl, _context.BlockRegistry);
        
        _chunkProvider = _context.ChunkProvider;
        _terrainGenerator = _context.TerrainGenerator;
        
        _player = new PlayerCharacter(EdwinCraft.Diagnostics.FrameBenchmarkRun.Options != null ? EdwinCraft.Core.Player.ScriptedMovementInput.StartPosition : PlayerStartPosition, _inputManager, _context.World, _context.Physics);
        PlayerCamera = _player.Camera;
        if (_context.ChunkStore is { } store && EdwinCraft.Core.Terrain.Persistence.PlayerSave.TryLoad(store.Directory) is { } saved)
        {
            _player.Restore(saved);
            // Worlds saved before world.json kept the time in player.json.
            TimeOfDay = savedWorld?.TimeOfDay ?? saved.TimeOfDay ?? DayCycle.StartTime;
        }
        else TimeOfDay = savedWorld?.TimeOfDay ?? DayCycle.StartTime;
        _weatherSeconds = savedWorld?.WeatherSeconds ?? 0;
        if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options != null) PlayerCamera.Rotate(0, -EdwinCraft.Core.Player.ScriptedMovementInput.StartPitchDegrees);

        SinceDeath = null;
        _player.Respawned += () => SinceDeath = System.Diagnostics.Stopwatch.StartNew();
        _playerRenderer = new Renderer(_chunkProvider);
        _playerRenderer.Setup(PlayerCamera, _gl, _terrainTexture);
        if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options == null)
        {
            _particles = new BlockParticles();
            var registry = _context.BlockRegistry;
            _player.BlockBroken += (position, id) => _particles.Spawn(position, registry.Get(id, EdwinCraft.Core.Blocks.BlockDefinitionLoader.Top));
            _sound = EdwinCraft.Audio.SoundPlayer.TryCreate();
            if (_sound is { } sound)
            {
                var settings = _context.Settings;
                _player.BlockBroken += (position, id) => { if (settings.Sound) sound.PlayBreak(position, registry.GetSoundMaterial(id)); };
                _player.BlockPlaced += (position, _) => { if (settings.Sound) sound.PlayPlace(position); };
            }
            _playerRenderer.Particles = _particles;
            _characters = new CharacterCast(CharacterCast.LoadModels(), _context.World, _context.BlockRegistry);
            _rain = new Rain();
            _playerRenderer.Rain = _rain;
            _fireflies = new Fireflies();
            _playerRenderer.Fireflies = _fireflies;
            // Effects near the player move along when it wraps to the other side of the world.
            _player.Wrapped += offset =>
            {
                _particles.Shift(offset);
                if (DebugCamera == null) { _rain.Shift(offset); _fireflies.Shift(offset); }
            };
        }

        if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options is { } options)
        {
            _playerRenderer.Coverage = new();
            _benchmark = new(options, _context.Settings, $"{gl.GetStringS(StringName.Vendor)} / {gl.GetStringS(StringName.Renderer)} / {gl.GetStringS(StringName.Version)}");
            _benchmark.AttachGpuTimer(new(new EdwinCraft.Diagnostics.GlTimerQueries(gl)));
            _playerMovement = new PlayerMovement(_player, _benchmark.Input, _context.Settings);
            _inputManager.SetActionBindings(Actions.DestroyBlock, () => { });
            _inputManager.SetActionBindings(Actions.PlaceBlock, () => { });
            _inputManager.SetActionBindings(Actions.PickBlock, () => { });
            _inputManager.SetActionBindings(Actions.ToggleWalkMode, () => { });
            for (int slot = 0; slot < 9; slot++) _inputManager.SetActionBindings(Actions.HotbarSlot1 + slot, () => { });
            _inputManager.SetActionBindings(Actions.Fullscreen, () => { });
            _inputManager.SetActionBindings(Actions.Borderless, () => { });
        }
        else _playerMovement = new PlayerMovement(_player, _inputManager, _context.Settings);

        //Egui.NET
        _uiContext = new Context();
        _uiIntegration = new GameEguiIntegration(_uiContext, WindowSetup.Window, inputContext, _inputManager);
        
        // The requestor subscribes to player chunk changes and schedules terrain requests.
        _chunkRequestor = new ChunkRequestor(_player, _chunkProvider, _context.Settings);
        _lodRing = new LodRingRequestor(_player, _chunkProvider, _context.Settings);
        _chunkRequestor.AllChunksUnloaded += _lodRing.Invalidate;
        _resources = new(() => _chunkRequestor.Stop(TimeSpan.Zero) & _lodRing.Stop(TimeSpan.Zero), () => _context.Shutdown(TimeSpan.Zero), _playerRenderer, _terrainTexture);
        
        var jobContext = new JobContext(_terrainGenerator, _chunkProvider, _context.BlockRegistry);
        _context.JobScheduler.Start(_context.CoreAvailability.GetCores(), jobContext);
        
        _uiManager = new UIManager(_chunkRequestor)
        {
            Resume = TogglePause,
            ReturnToMenu = ReturnToMenu,
            ShowWorldGraph = ShowWorldGraph,
            Teleport = Teleport,
            Quit = () => WindowSetup.Window.Close()
        };

        // Request the initial chunk selection around the player.
        _player.ForceChunkUpdate();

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
            if (_benchmark == null)
            {
                UpdateThirdPersonCamera();
                _characters?.FillDraws(_playerRenderer.Characters, DebugCamera != null || ThirdPersonCamera != null, PlayerFeet, PlayerCamera.Front);
                var viewer = DebugCamera ?? ThirdPersonCamera ?? PlayerCamera;
                _sound?.SetListener(viewer.Position, viewer.Front, viewer.GlobalUp);
                _sound?.SetVolume(_context.Settings.SoundVolume);
                _sound?.SetCrickets(CricketLoudness(_context.Settings.DayNight ? DayCycle.Light(TimeOfDay) : 1f, RainIntensity,
                    _context.Settings.Sound && !Paused, viewer.Position.Y < TerrainGenerator.SeaLevel));
                _sound?.SetBirds(BirdLoudness(_context.Settings.DayNight ? DayCycle.Light(TimeOfDay) : 1f, RainIntensity,
                    _context.Settings.Sound && !Paused, viewer.Position.Y < TerrainGenerator.SeaLevel || viewer.Position.Y > Rain.SnowLine));
                _sound?.SetRain(RainLoudness(RainIntensity, eye: viewer.Position, _context.Settings.Sound && !Paused,
                    _context.World.IsFluid((int)MathF.Floor(viewer.Position.X), (int)MathF.Floor(viewer.Position.Y), (int)MathF.Floor(viewer.Position.Z))));
                PlayFootsteps();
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
        if (_screenshotRequested)
        {
            _screenshotRequested = false;
            TakeScreenshot();
        }
        _benchmark?.EndFrame(deltaTime, System.Diagnostics.Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds,
            _chunkProvider, _playerRenderer.Coverage?.Resident ?? 0, _playerRenderer.Coverage?.Drawn ?? 0, _chunkRequestor.LastUpdateFailure != null, !_chunkRequestor.IsUpdating);
        if (_benchmark?.Finished == true) WindowSetup.Window.Close();
    }
    
    private NodeEditorLink? _nodeEditor;
    private bool _nodeEditorOpened;
    private bool _liveTreeApplied;
    private System.Diagnostics.Stopwatch? _liveTreeReload;
    private EdwinCraft.Audio.SoundPlayer? _sound;
    private readonly EdwinCraft.Audio.Footsteps _footsteps = new();
    private long _lastInWater = System.Diagnostics.Stopwatch.GetTimestamp(); // no splash when a world starts in the water
    private long _lastFovFrame = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>
    /// After a live tree, reports how long the reload took until every queue (selection, generation,
    /// meshing, upload) was empty: the editing latency for the loaded area.
    /// </summary>
    private void ReportLiveTreeReload()
    {
        if (_liveTreeReload is not { } timer) return;
        var queues = _chunkProvider.JobScheduler!.QueueDepths;
        if (_chunkRequestor.IsUpdating || queues.Generation > 0 || queues.Mesh > 0
            || !_chunkProvider.PendingMeshRequests.IsEmpty || !_chunkProvider.UploadQueue.IsEmpty) return;
        _liveTreeReload = null;
        double seconds = timer.Elapsed.TotalSeconds;
        Console.WriteLine($"[NodeEditor] Terrain regenerated in {seconds:0.00} s");
        NodeEditorStatus = $"{(ShowingWorldGraph ? "world graph" : "applied tree")} {DateTime.Now:HH:mm:ss}, ready in {seconds:0.0} s (saving off)";
    }
    /// <summary>The last node tree applied from the Node Editor this session; null when none was applied.</summary>
    public static string? LiveTree { get; internal set; }

    /// <summary>
    /// Makes the live tree the world graph for the next start (pause menu). The current session keeps
    /// running unsaved; the next start opens the world of that graph, which is separate from the old one.
    /// </summary>
    public static bool KeepLiveTreeAsWorldGraph(GameSettings settings, string? settingsPath = null)
    {
        if (LiveTree is not { } tree || !NoiseCalculator.IsValidNodeTree(tree)) return false;
        settings.Worldtype = tree;
        // Written now as well as on exit, so a crash does not lose the kept tree.
        UserSettings.From(settings).TrySave(settingsPath ?? UserSettings.DefaultPath);
        Console.WriteLine("[NodeEditor] The live tree is now the world graph for the next start.");
        return true;
    }

    private double _sinceNodeEditorPoll;
    /// <summary>Seconds between checks of the FastNoise2 Node Editor's shared memory.</summary>
    public const double NodeEditorPollSeconds = 0.5;

    /// <summary>Applies a node tree selected in a running FastNoise2 Node Editor and regenerates the terrain.</summary>
    private void PollNodeEditor(double deltaTime)
    {
        if (!_context.Settings.NodeEditorLink) return;
        _sinceNodeEditorPoll += deltaTime;
        if (_sinceNodeEditorPoll < NodeEditorPollSeconds) return;
        _sinceNodeEditorPoll = 0;
        if (OpenNodeEditorLink()?.Poll() is not { } tree) return;
        if (!_context.NoiseCalculator.TrySetNodeTree(tree))
        {
            Console.WriteLine("[NodeEditor] Ignored a node tree that did not decode.");
            NodeEditorStatus = $"ignored invalid tree {DateTime.Now:HH:mm:ss}";
            return;
        }
        Console.WriteLine($"[NodeEditor] Applied node tree {tree}");
        LiveTree = tree;
        ShowingWorldGraph = false;
        RegenerateForSwappedTree("applied tree");
    }

    /// <summary>True while the terrain shows the world graph again after live trees (pause menu).</summary>
    public static bool ShowingWorldGraph { get; private set; }

    /// <summary>
    /// Switches the terrain back to the world graph after live editing, for comparison (pause menu).
    /// The next tree from the editor replaces it again; saving stays off for the session.
    /// </summary>
    private void ShowWorldGraph()
    {
        if (LiveTree == null || ShowingWorldGraph || !_context.NoiseCalculator.TrySetNodeTree(_context.Settings.Worldtype)) return;
        Console.WriteLine("[NodeEditor] Showing the world graph again.");
        ShowingWorldGraph = true;
        RegenerateForSwappedTree("world graph");
    }

    /// <summary>Regenerates the loaded area after the node tree changed; the first change detaches the save.</summary>
    private void RegenerateForSwappedTree(string what)
    {
        if (!_liveTreeApplied)
        {
            // The world's save belongs to its own graph: from now on nothing is loaded from or written to it.
            _liveTreeApplied = true;
            _chunkProvider.DetachStore();
            SavePlayer();
            Console.WriteLine("[NodeEditor] Saving is off for this session so the live terrain does not mix into the saved world.");
        }
        NodeEditorStatus = $"{what} {DateTime.Now:HH:mm:ss} (saving off)";
        _liveTreeReload = System.Diagnostics.Stopwatch.StartNew();
        _chunkRequestor.Reload();
    }

    /// <summary>Describes the aimed block for the overlay; the text is rebuilt only when the block or its id changes.</summary>
    private void UpdateAimedBlock()
    {
        ushort id = _aimBlock is { } a ? _context.World.GetBlockAt(a.X, a.Y, a.Z) : (ushort)0;
        if (_aimBlock == _describedAim && id == _describedAimId) return;
        _describedAim = _aimBlock; _describedAimId = id;
        AimedBlock = _aimBlock is { } b ? $"{_context.BlockRegistry.GetBlockName(id) ?? "?"} at {WorldWrap.Block(b.X)}, {b.Y}, {WorldWrap.Block(b.Z)}" : null;
    }

    /// <summary>
    /// How loud the rain loop plays: the rain intensity, much quieter for snow above the snow line, and
    /// silent under water, while paused or with sounds off.
    /// </summary>
    internal static float RainLoudness(float intensity, System.Numerics.Vector3 eye, bool soundOn, bool underWater) =>
        !soundOn || underWater ? 0 : eye.Y > Rain.SnowLine ? intensity * 0.25f : intensity;

    /// <summary>
    /// How loud the night crickets play: rising as the light fades below about half daylight, hushed by
    /// rain, and silent below sea level (underground or under water), while paused or with sounds off.
    /// </summary>
    internal static float CricketLoudness(float daylight, float rainIntensity, bool soundOn, bool belowSeaLevel)
    {
        if (!soundOn || belowSeaLevel) return 0;
        // DayCycle.Light runs from NightLight (0.25) at midnight to 1 at day.
        float night = Math.Clamp((0.6f - daylight) / (0.6f - DayCycle.NightLight), 0f, 1f);
        return night * (1 - rainIntensity);
    }

    /// <summary>
    /// How loud the daytime birds sing: the mirror of the crickets, full in daylight and fading out below about
    /// three quarters of it, hushed by rain, silent below sea level and up in the snow.
    /// </summary>
    internal static float BirdLoudness(float daylight, float rainIntensity, bool soundOn, bool outOfReach)
    {
        if (!soundOn || outOfReach) return 0;
        float day = Math.Clamp((daylight - 0.6f) / (0.9f - 0.6f), 0f, 1f);
        return day * (1 - Math.Clamp(rainIntensity, 0f, 1f));
    }

    /// <summary>Plays a step sound for the block under a walking player's feet every stride, and a splash on entering water.</summary>
    private void PlayFootsteps()
    {
        if (_sound is not { } sound) return;
        var body = _player.Body;
        bool inWater = body?.InFluid == true;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        // Entering the water splashes once. Bobbing at the surface while swimming leaves the water for a moment,
        // so only a dip after at least half a second out of the water counts.
        if (inWater && System.Diagnostics.Stopwatch.GetElapsedTime(_lastInWater, now).TotalSeconds > 0.5 && _context.Settings.Sound)
            sound.PlaySplash(body!.Position);
        if (inWater || body == null) _lastInWater = now;
        bool walking = body is { OnGround: true, InFluid: false } && !Paused;
        if (!_footsteps.Advance(body?.Position ?? default, walking) || !_context.Settings.Sound) return;
        var feet = body!.Position;
        ushort below = _context.World.GetBlockAt((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Y - 0.05f), (int)MathF.Floor(feet.Z));
        sound.PlayStep(feet, _context.BlockRegistry.GetSoundMaterial(below));
    }

    /// <summary>Samples the density at the camera's block and at the aimed block when either moves or the tree changes.</summary>
    private void SampleDensityHere()
    {
        var p = (DebugCamera ?? PlayerCamera).Position;
        var block = ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z));
        string tree = _context.NoiseCalculator.CurrentNodeTree;
        bool treeChanged = !ReferenceEquals(_densityTree, tree);
        _densityTree = tree;
        if (treeChanged || _densityBlock != block)
        {
            _densityBlock = block;
            DensityHere = _context.NoiseCalculator.GetNoiseValues(WorldWrap.Block(block.Item1), block.Item2, WorldWrap.Block(block.Item3), 1, 1, 1)[0];
        }
        if (treeChanged || _densityAimBlock != _aimBlock)
        {
            _densityAimBlock = _aimBlock;
            // Canonical position: an aimed block across the border is sampled where its terrain comes from.
            DensityAimed = _aimBlock is { } aim ? _context.NoiseCalculator.GetNoiseValues(WorldWrap.Block(aim.X), aim.Y, WorldWrap.Block(aim.Z), 1, 1, 1)[0] : null;
        }
    }

    /// <summary>Sets up the shared memory once; null (and a status) when the native library is missing.</summary>
    private NodeEditorLink? OpenNodeEditorLink()
    {
        if (_nodeEditorOpened) return _nodeEditor;
        _nodeEditorOpened = true;
        _nodeEditor = NodeEditorLink.TryCreate();
        NodeEditorStatus = _nodeEditor == null ? "NodeEditorIpc library missing" : "listening";
        if (_nodeEditor == null) Console.WriteLine("[NodeEditor] Could not load the NodeEditorIpc library; the live link is off.");
        return _nodeEditor;
    }

    /// <summary>F6: adds the terrain's current tree to a running Node Editor's graph (only with the link enabled).</summary>
    private void SendTreeToNodeEditor()
    {
        if (!_context.Settings.NodeEditorLink) return;
        bool sent = OpenNodeEditorLink()?.SendImportRequest(_context.NoiseCalculator.CurrentNodeTree) == true;
        Console.WriteLine(sent ? "[NodeEditor] Sent the terrain tree to the editor." : "[NodeEditor] Could not send the terrain tree.");
        NodeEditorStatus = sent ? $"sent tree {DateTime.Now:HH:mm:ss}" : "could not send";
    }

    /// <summary>F8: copies the terrain's current encoded tree to the clipboard and the log, so a live-edited tree can be kept.</summary>
    private void CopyNodeTree()
    {
        if (!_context.Settings.NodeEditorLink) return;
        string tree = _context.NoiseCalculator.CurrentNodeTree;
        bool copied = _inputManager.SetClipboardText(tree);
        Console.WriteLine($"[NodeEditor] Current node tree{(copied ? " (copied to the clipboard)" : "")}: {tree}");
        NodeEditorStatus = copied ? $"copied tree {DateTime.Now:HH:mm:ss}" : "tree written to the log";
    }

    /// <summary>F7: starts the FastNoise2 Node Editor with the terrain's current tree (only with the link enabled).</summary>
    private void StartNodeEditor()
    {
        if (!_context.Settings.NodeEditorLink) return;
        OpenNodeEditorLink();
        bool started = NodeEditorLink.StartEditor(_context.NoiseCalculator.CurrentNodeTree);
        Console.WriteLine(started
            ? "[NodeEditor] Started the Node Editor."
            : $"[NodeEditor] NodeEditor executable not found: put it next to the game or set {NodeEditorLink.EditorPathVariable}.");
        NodeEditorStatus = started ? $"started editor {DateTime.Now:HH:mm:ss}" : "editor executable not found";
    }

    public void Update(double deltaTime)
    {
        if (_benchmark?.MeasurementComplete == true) return;
        if (_benchmark == null && Paused) { _chunkProvider.RequestMeshes(); _lodRing.ReleaseCovered(); return; }
        if (_benchmark == null)
        {
            _playerMovement.MovementUpdate(deltaTime);
            _player.UpdateHeldActions(deltaTime);
            _particles?.Update((float)deltaTime);
            _sound?.UpdateMusic((float)deltaTime, _context.Settings.Music && _context.Settings.Sound);
            _characters?.Update((float)deltaTime, PlayerFeet, PlayerCamera.Front, _player.Body, _context.Settings.Npcs,
                npc => { if (_context.Settings.Sound) _sound?.PlayVoice(npc.Body.Position + new System.Numerics.Vector3(0, 1.5f, 0), npc.Animator.Model.Name); });
            _weatherSeconds += deltaTime;
            RainIntensity = _context.Settings.Weather ? Rain.Intensity(_weatherSeconds) : 0;
            _playerRenderer.RainIntensity = RainIntensity;
            if (RainIntensity == 0) _rain?.Clear();
            else _rain?.Update((float)deltaTime, (DebugCamera ?? PlayerCamera).Position, RainIntensity, _context.World.IsSolidForMovement);
            UpdateFireflies((float)deltaTime);
            for (int steps = _tick.Advance(deltaTime); steps > 0; steps--) FixedUpdate(_tick.StepSeconds);
        }
        else
        {
            _benchmark.Update(_playerMovement, PlayerCamera);
            // Frame benchmarks already update at a fixed 60 Hz.
            Autosave(deltaTime);
        }
        _lodRing.ReleaseCovered();
        if (_benchmark == null) ReportLiveTreeReload();
        if (_context.Settings.DayNight) TimeOfDay = DayCycle.Advance(TimeOfDay, deltaTime, _context.Settings.DayLengthSeconds);
        _chunkProvider.RequestMeshes();
    }

    // The frame-rate independent simulation tick (GameSettings.UpdateRate, 60 Hz). Camera, input and visuals
    // run every frame in Update; world simulation runs here, and so will syncing player movement with a server.
    private readonly FixedTick _tick = new(GameSettings.Current.UpdateRate > 0 ? GameSettings.Current.UpdateRate : GameSettings.DefaultUpdateRate);

    /// <summary>Simulation tick rate in ticks per second.</summary>
    public double TickRate => 1 / _tick.StepSeconds;

    private void FixedUpdate(double seconds)
    {
        GrowGrass((float)seconds);
        PollNodeEditor(seconds);
        if (UIManager.ShowDebugUi) SampleDensityHere();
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
    private bool _screenshotRequested;

    /// <summary>Folder for F2 screenshots, next to the saves folder.</summary>
    public static string ScreenshotDirectory =>
        Path.Combine(Path.GetDirectoryName(GameSettings.DefaultSaveDirectory)!, "screenshots");

    /// <summary>Reads the finished frame and writes it as a PNG on a background thread.</summary>
    private unsafe void TakeScreenshot()
    {
        var size = WindowSetup.Window.FramebufferSize;
        int width = size.X, height = size.Y;
        if (width <= 0 || height <= 0) return;
        byte[] pixels = new byte[width * height * 4];
        _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
        fixed (byte* data = pixels)
            _gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        string path = Path.Combine(ScreenshotDirectory, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.png");
        _ = Task.Run(() =>
        {
            try
            {
                // The back buffer may carry alpha below 1; screenshots are opaque.
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                PngWriter.FlipRows(pixels, width, height);
                Directory.CreateDirectory(ScreenshotDirectory);
                File.WriteAllBytes(path, PngWriter.Encode(pixels, width, height));
                Console.WriteLine($"[Screenshot] {path}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[Screenshot] Could not save {path}: {e.Message}");
            }
        });
    }
    private StateManager? _manager;

    /// <summary>Whether the pause menu is open: movement, block actions and time stop, the mouse is free.</summary>
    public static bool Paused { get; private set; }

    /// <summary>Teleports to typed coordinates and resumes; false (staying paused) when the text is not "x z" or "x y z".</summary>
    private bool Teleport(string text)
    {
        if (!TeleportTarget.TryParse(text, _player.Camera.Position.Y, out var target)) return false;
        _player.Teleport(target);
        if (Paused) TogglePause();
        return true;
    }

    /// <summary>Whether the open pause screen is the crafting menu (E) instead of the pause menu.</summary>
    public static bool CraftingOpen { get; private set; }

    /// <summary>Recipes available with the current content (resolved when the world starts).</summary>
    public static IReadOnlyList<global::EdwinCraft.Core.Player.Recipe> Recipes { get; private set; } = [];

    /// <summary>The walking player's inventory; null while flying or outside a world.</summary>
    public static global::EdwinCraft.Core.Player.Inventory? SurvivalInventory => _player is { IsWalking: true } player ? player.Inventory : null;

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
    private BlockParticles? _particles;
    private CharacterCast? _characters;
    /// <summary>Feet of the player figure: below the eyes even while flying, where there is no body.</summary>
    private static Vector3 PlayerFeet => PlayerCamera.Position - new Vector3(0, EdwinCraft.Core.PhysicsSystem.PlayerBody.EyeHeight, 0);
    private Rain? _rain;
    private Fireflies? _fireflies;
    private ushort _grassId;

    /// <summary>Fireflies come out with the same night curve as the crickets (no day-night cycle means day).</summary>
    private void UpdateFireflies(float seconds)
    {
        if (_fireflies == null) return;
        var world = _context.World;
        if (_grassId == 0) _grassId = _context.BlockRegistry.GetRoleBlock(global::EdwinCraft.Core.Blocks.BlockRoles.Grass);
        float daylight = _context.Settings.DayNight ? DayCycle.Light(TimeOfDay) : 1f;
        float night = Math.Clamp((0.6f - daylight) / (0.6f - DayCycle.NightLight), 0f, 1f);
        ushort grass = _grassId;
        _fireflies.Update(seconds, (DebugCamera ?? PlayerCamera).Position, night, RainIntensity,
            (x, y, z) => world.GetBlockAt(x, y, z) == grass, (x, y, z) => world.GetBlockAt(x, y, z) == 0);
    }

    private readonly GrassSpread _grassSpread = new();
    private ushort _spreadDirtId, _spreadGrassId;

    /// <summary>Grass grows back over bare dirt near the player (see <see cref="GrassSpread"/>); not while a live tree is shown.</summary>
    private void GrowGrass(float seconds)
    {
        if (_liveTreeApplied) return;
        var registry = _context.BlockRegistry;
        if (_spreadGrassId == 0)
        {
            _spreadDirtId = registry.GetRoleBlock(global::EdwinCraft.Core.Blocks.BlockRoles.Dirt);
            _spreadGrassId = registry.GetRoleBlock(global::EdwinCraft.Core.Blocks.BlockRoles.Grass);
        }
        var world = _context.World;
        _grassSpread.Update(seconds, PlayerCamera.Position, world.GetBlockAt, (x, y, z, id) => world.SetBlock(x, y, z, id), _spreadDirtId, _spreadGrassId);
    }
    private double _weatherSeconds;
    /// <summary>Current rain strength in [0, 1].</summary>
    public static float RainIntensity { get; private set; }

    /// <summary>The world being played, as world.json describes it (captured when the world starts).</summary>
    private WorldManifest _world = new();

    /// <summary>Saves the player (player.json) and the world's description and clock (world.json).</summary>
    private void SavePlayer()
    {
        if (_player == null || _liveTreeApplied || _context?.ChunkStore is not { } store) return;
        _player.CaptureSave().TrySave(store.Directory);
        (_world with { TimeOfDay = TimeOfDay, WeatherSeconds = _weatherSeconds }).TrySave(store.Directory);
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
            _nodeEditor?.Dispose();
            _sound?.Dispose();
            _sound = null;
            _retro?.Dispose();
            _retro = null;
            NodeEditorStatus = null;
            LiveTree = null;
            ShowingWorldGraph = false;
            ThirdPersonCamera = null;
            // The next world may use another seed with the same tree: sample afresh.
            _densityTree = null; _densityBlock = _aimBlock = _densityAimBlock = null;
            DensityHere = DensityAimed = null;
            AimedBlock = null; _describedAim = null; _describedAimId = 0;
        }
        _exited = _resources?.TryShutdown() ?? true;
        // Chunk jobs have stopped: the menu and the next world start without wrapping.
        if (_exited) WorldWrap.Disable();
        return _exited;
    }
    
    /// <summary>Camera behind the player while third person (F5) is on; null in first person.</summary>
    public static Camera? ThirdPersonCamera { get; private set; }
    /// <summary>Distance of the third-person camera behind the eyes, shortened in front of terrain.</summary>
    public const float ThirdPersonDistance = 4f;

    /// <summary>How far behind the eyes the camera can go (up to <see cref="ThirdPersonDistance"/>) and stay 0.3 blocks clear of solid blocks.</summary>
    internal static float ThirdPersonDistanceFor(System.Numerics.Vector3 eye, System.Numerics.Vector3 back, Func<int, int, int, bool> isSolid)
    {
        const float step = 0.1f, margin = 0.3f;
        float distance = 0;
        while (distance + step <= ThirdPersonDistance + 1e-4f)
        {
            var p = eye + back * (distance + step + margin);
            if (isSolid((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z))) break;
            distance += step;
        }
        return distance;
    }

    private static void ToggleThirdPerson()
    {
        if (DebugCamera != null) return; // The debug camera already shows the player from outside.
        if (ThirdPersonCamera == null)
        {
            ThirdPersonCamera = new Camera(PlayerCamera.Position) { AspectRatio = PlayerCamera.AspectRatio };
            _playerRenderer.SetCamera(ThirdPersonCamera);
        }
        else
        {
            PlayerCamera.AspectRatio = ThirdPersonCamera.AspectRatio; // The window may have been resized meanwhile.
            ThirdPersonCamera = null;
            _playerRenderer.SetCamera(PlayerCamera);
        }
    }

    /// <summary>Places the third-person camera behind the player's eyes, in front of any terrain in between.</summary>
    private void UpdateThirdPersonCamera()
    {
        if (ThirdPersonCamera is not { } camera) return;
        var eye = PlayerCamera.Position;
        var back = -PlayerCamera.Front;
        camera.Position = eye + back * ThirdPersonDistanceFor(eye, back, _context.World.IsSolidForMovement);
        camera.Front = PlayerCamera.Front;
        camera.Yaw = PlayerCamera.Yaw;
        camera.Pitch = PlayerCamera.Pitch;
    }

    private static void ToggleDebugCamera()
    {
        if (ThirdPersonCamera != null) ToggleThirdPerson();
        if (DebugCamera == null)
        {
            DebugCamera = new Camera(PlayerCamera.Position)
            {
                Front = PlayerCamera.Front,
                Pitch = PlayerCamera.Pitch,
                Yaw = PlayerCamera.Yaw
            };
            // Only the view moves: the renderer keeps culling with the player camera, so the debug camera shows
            // exactly what the player's frustum and LOD selection keep, from outside (with the frustum outlined).
            _playerMovement.SetActiveCamera(DebugCamera);
        }
        else
        {
            _playerMovement.UsePlayerCamera();
            DebugCamera = null;
        }
    }
}
