using EdwinCraft.Core.Engine;

namespace EdwinCraft.Core.Settings;

/// <summary>Stores settings for one engine instance.</summary>
public class GameSettings : IWorldSettings, ISessionRules, IClientSettings
{
    private readonly Lock _lock = new();

    // Gameplay minimum; raw properties remain available for low-level geometry tests.
    public const int MinimumRenderDistance = 5;

    // Render distances
    public int RenderDistance { get; set; } = 20;
    /// <summary>
    /// Detail of the far terrain: each level is shown up to this many of its own chunks away, then the next one, with
    /// cells twice as wide, takes over (LOD1 chunks are 32 blocks, so 20 shows LOD1 up to 640 blocks). A cell therefore
    /// never looks larger than 1 / (8 * this) of its distance, about 8 pixels at the default on a 1080p screen.
    /// </summary>
    public int Lod1Distance { get; set; } = 20;
    /// <summary>Show far terrain beyond the LOD0 render distance (see <c>LodTree</c>).</summary>
    public bool Lod { get; set; } = true;
    /// <summary>
    /// How far terrain is visible, in blocks. The number of LOD levels follows from it; a wrap-around world shows at most
    /// half its circumference.
    /// </summary>
    public int ViewDistance { get; set; } = MaxViewDistance;
    public const int MinViewDistance = 512;
    public const int MaxViewDistance = 8192;
    /// <summary>Coarsest LOD level the octree uses (cells of 256 blocks).</summary>
    public const int MaxLodLevels = 8;
    /// <summary>
    /// Far levels from <see cref="FirstSmoothLodLevel"/> up are smooth surfaces built from the density field (surface
    /// nets) instead of cubes; nearer levels stay blocky.
    /// </summary>
    public bool SmoothFarTerrain { get; set; } = true;
    public const int FirstSmoothLodLevel = 4;

    /// <summary>Whether chunks at a LOD level are generated as smooth surfaces with the current settings.</summary>
    public bool IsSmoothLevel(int lodLevel) => SmoothFarTerrain && lodLevel >= FirstSmoothLodLevel;
    public int VerticalRenderDistance { get; set; } = 15;
    
    // Chunk generation
    public int MaxChunkMeshesInRam { get; set; } = 200;
    
    // Movement
    public float PlayerMoveSpeed { get; set; } = 10f;
    public bool CanFly { get; set; } = true;
    public Difficulty Difficulty { get; set; } = Difficulty.Normal;
    public float MouseSensitivity { get; set; } = 0.1f;
    /// <summary>Moving the mouse up looks down.</summary>
    public bool InvertMouseY { get; set; }
    /// <summary>Vertical field of view in degrees.</summary>
    public float FieldOfView { get; set; } = DefaultFieldOfView;
    public const float DefaultFieldOfView = 45f;
    public const float MinFieldOfView = 30f;
    public const float MaxFieldOfView = 110f;
    
    // World generation
    public int Seed { get; set; } = 1;
    /// <summary>The built-in world graph (encoded FastNoise2 node tree).</summary>
    public const string DefaultWorldtype = "FQkECG8SgzoLAADIwwQCHAkM@BpkEJFgIECKabRDsLAAC8QRs@B/BAoGEOxROL4Yj8L1PRQCFgIXCQ0JC@BPBABAPhehQ/C3sULj8EAwrXozsEChwJLgAB@BCSUJCw@ACVEEI/C9T0YZmYmwCAC@BOAI@BKJAjNzMw+CQk@B+QhAfhes+GM3MTD8MEiQIzczMPgkJ@BMEIIAQ@ABDNzMy+G@BD8kAv8MAAvsUTg+DAsAAIA/DA==";
    /// <summary>
    /// The built-in graph of a world with a planet (<see cref="PlanetMap"/>), where the map makes the ground and the graph
    /// only shapes steep rock: simplex noise in all three dimensions, from about -1 to 1.
    /// </summary>
    public const string PlanetWorldtype = "DQACAAAACGZmJkAJBgAAAAhCBAPNzMw+BA==";
    /// <summary>The built-in graph for the kind of world that is chosen.</summary>
    public string BuiltInWorldtype => PlanetMap ? PlanetWorldtype : DefaultWorldtype;
    public string Worldtype { get; set; } = DefaultWorldtype;
    /// <summary>
    /// Chunks from the origin to the border. The default makes a planet 16 km around, so the far side is just past the
    /// largest <see cref="ViewDistance"/>.
    /// </summary>
    public int MapSize { get; set; } = DefaultMapSize;
    public const int DefaultMapSize = 512;
    public const int MaxMapSize = 1024;
    /// <summary>Map size of worlds saved without one (before <c>world.json</c> existed), unless the player set another.</summary>
    public const int LegacyMapSize = 100;

    /// <summary>
    /// The nearest size whose planet the coarse LOD levels can tile: multiples of 32 (LOD6) from 64 up. Other sizes
    /// work, but stop at a finer level and therefore at a shorter view distance.
    /// </summary>
    public static int TileableMapSize(int size) => size < 64 ? size : Math.Min(MaxMapSize, (size + 16) / 32 * 32);
    /// <summary>
    /// Planet world: X and Z wrap around at the map border, so walking straight ahead leads back to
    /// the start (see <c>WorldWrap</c>). Off: the map ends at <see cref="MapSize"/> with empty space beyond.
    /// </summary>
    public bool WrapWorld { get; set; } = true;

    /// <summary>
    /// A new world gets a map of the whole planet, calculated before it starts (<see cref="Terrain.Planet.PlanetAtlas"/>).
    /// The ground follows it. Off by default as long as climate, rivers and settlements do not.
    /// </summary>
    public bool PlanetMap { get; set; }

    /// <summary>Root folder for saved worlds; null disables saving (tests and benchmarks).</summary>
    public string? SaveDirectory { get; set; }
    /// <summary>The name and server ("host:port") last typed to join a server; null for the defaults.</summary>
    public string? PlayerName { get; set; }
    public string? ServerAddress { get; set; }

    /// <summary>Grow trees on grass during generation.</summary>
    public bool Trees { get; set; } = true;
    /// <summary>
    /// With <see cref="Trees"/>: trees are mesh trees that grow and can be felled (<c>Vegetation.Forest</c>) instead of
    /// the old log-and-leaves block trees; bushes and cacti stay blocks either way.
    /// </summary>
    public bool NaturalTrees { get; set; } = true;
    /// <summary>Carve spaghetti caves below y 48 (see CaveCarver).</summary>
    public bool Caves { get; set; } = true;
    /// <summary>Scatter ore veins (blocks whose file has an "ore" block, see OrePlacer) through stone.</summary>
    public bool Ores { get; set; } = true;
    /// <summary>Fill caves below <c>TerrainGenerator.LavaLevel</c> with lava (the <c>lava</c> role) instead of water or air.</summary>
    public bool Lava { get; set; } = true;
    /// <summary>Put up houses and ruins from <c>Content/&lt;Namespace&gt;/Structures</c>.</summary>
    public bool Structures { get; set; } = true;
    /// <summary>With <see cref="Structures"/>: places to discover, such as temples and old mines, where no house stands.</summary>
    public bool Landmarks { get; set; } = true;
    /// <summary>With <see cref="Caves"/>: dig large caverns from <c>Content/&lt;Namespace&gt;/Caverns</c> with a way down from the surface.</summary>
    public bool Caverns { get; set; } = true;

    /// <summary>Surface biomes (meadow, forest, plains, desert, snowy): top blocks and tree density per region (<c>Biomes</c>).</summary>
    public bool Biomes { get; set; } = true;

    /// <summary>Fill air below <c>TerrainGenerator.SeaLevel</c> with water.</summary>
    public bool Water { get; set; } = true;

    /// <summary>Per-user default save root used by the game. The folder need not exist yet.</summary>
    public static string DefaultSaveDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "EdwinCraft", "saves");
    
    // Graphics
    /// <summary>Horizontal distance fog at the render distance edge.</summary>
    public bool Fog { get; set; } = true;
    /// <summary>Advance the time of day; when off, it stays at noon-like full daylight.</summary>
    public bool DayNight { get; set; } = true;
    /// <summary>Draw water see-through (screen-door pattern) so terrain under it stays visible.</summary>
    public bool SeeThroughWater { get; set; } = true;
    /// <summary>Draw a sky gradient with a sun instead of a flat clear color.</summary>
    public bool SkyGradient { get; set; } = true;
    /// <summary>Drifting clouds in the sky gradient (needs <see cref="SkyGradient"/>).</summary>
    public bool Clouds { get; set; } = true;
    /// <summary>How far grass blades stand on grass blocks, in blocks; 0 draws none.</summary>
    public int GrassDistance { get; set; } = DefaultGrassDistance;
    public const int DefaultGrassDistance = 64;
    public const int MaxGrassDistance = 128;
    /// <summary>
    /// Whether the sun casts shadows, as far as there is terrain. Needs a graphics card that can trace rays; on others the
    /// setting does nothing.
    /// </summary>
    public bool SunShadows { get; set; } = true;
    /// <summary>Samples per pixel that smooth the edges of blocks and blades: 1 (off), 2, 4 or 8.</summary>
    public int Antialiasing { get; set; } = 4;
    public const int MaxAntialiasing = 8;
    /// <summary>Width and height of the picture of the world in percent of the window; the UI stays sharp.</summary>
    public int RenderScale { get; set; } = MaxRenderScale;
    public const int MinRenderScale = 50, MaxRenderScale = 100;
    /// <summary>Whether what is brighter than white (lava, lamps, the sun) glows into its surroundings.</summary>
    public bool Glow { get; set; } = true;
    /// <summary>Whether blocks have small bumps and metal, water and glass mirror the sky and the sun.</summary>
    public bool Shine { get; set; } = true;

    /// <summary>Flickering film grain over the menus, as strong as the look of the UI has it.</summary>
    public bool FilmGrain { get; set; } = true;

    /// <summary>Shows what slows the game down and which settings help (<see cref="Diagnostics.PerformanceAdvisor"/>).</summary>
    public bool PerformanceTips { get; set; }
    public const float MinUiSize = 1, MaxUiSize = 3;
    /// <summary>How large the UI is drawn; whole and half steps keep its pixels sharp.</summary>
    public float UiSize { get; private set; } = 1;
    public void SetUiSize(float size) => UiSize = float.IsFinite(size) ? Math.Clamp(MathF.Round(size * 2) / 2, MinUiSize, MaxUiSize) : 1;
    /// <summary>Short sounds when blocks are broken or placed (silent when no audio device exists).</summary>
    public bool Sound { get; set; } = true;
    /// <summary>Calm background music now and then (needs <see cref="Sound"/>).</summary>
    public bool Music { get; set; } = true;
    /// <summary>Overall sound volume, 0..1 (see <see cref="SetSoundVolume"/>).</summary>
    public float SoundVolume { get; set; } = DefaultSoundVolume;
    public const float DefaultSoundVolume = 0.8f;
    /// <summary>
    /// Follow node trees selected in a running FastNoise2 Node Editor (live terrain editing). A
    /// development and debugging tool, so off by default; switched on in the start menu before a world starts.
    /// </summary>
    public bool NodeEditorLink { get; set; }
    /// <summary>
    /// The player's own key bindings: action name to comma-separated keys or mouse buttons, each optionally with a held
    /// key ("AltLeft+F, MouseButton4"); an empty text means no key. Actions not listed use their default.
    /// </summary>
    public IReadOnlyDictionary<string, string> KeyBindings { get; set; } = new Dictionary<string, string>();
    /// <summary>Size of the keyboard drawn on the controls page.</summary>
    public KeyboardFormat KeyboardFormat { get; set; }
    /// <summary>Draws an ISO keyboard (Europe: tall Enter, a key left of Y/Z) instead of an ANSI one (US).</summary>
    public bool KeyboardIso { get; set; } = true;
    /// <summary>UI language: the name of a file in Content/&lt;namespace&gt;/Text (see <see cref="Content.UiText"/>); null for the system's.</summary>
    public string? Language { get; set; }
    /// <summary>Ids of the mods the player switched off, and the loading order they want (see <see cref="Content.Mods.ModSet"/>).</summary>
    public IReadOnlyList<string> DisabledMods { get; set; } = [];
    public IReadOnlyList<string> ModOrder { get; set; } = [];
    /// <summary>Rain showers on a fixed schedule (see Rain).</summary>
    public bool Weather { get; set; } = true;
    /// <summary>Wandering low-poly NPCs around the player.</summary>
    public bool Npcs { get; set; } = true;
    /// <summary>Walking players get hungry and food fills them up; off, food heals directly. Each world keeps its own choice (world.json).</summary>
    public bool Hunger { get; set; } = true;
    /// <summary>Giants break blocks and fell trees; off, they go around them. Each world keeps its own choice (world.json).</summary>
    public bool GiantsBreakBlocks { get; set; } = true;
    /// <summary>Seconds between autosaves of edited chunks and the player; 0 saves only on exit.</summary>
    public float AutosaveSeconds { get; set; } = 30;
    /// <summary>Length of a full day-night cycle in seconds.</summary>
    public float DayLengthSeconds { get; set; } = 600;
    
    // Frame scheduling
    public const int DefaultUpdateRate = 60;
    public int UpdateRate { get; set; } = DefaultUpdateRate;
    public int FrameRate { get; set; } = 120;
    public event Action<int>? OnFpsChanged;
    
    public bool VSync { get; set; } = true;
    public event Action<bool>? OnVSyncChanged;

    /// <summary>The horizontal or vertical render distance was set, so other chunks may be needed.</summary>
    public event Action? OnRenderDistanceChanged;

    public GameSettings()
    {
    }

    public GameSettings Clone()
    {
        lock (_lock)
        {
            return new GameSettings
            {
                RenderDistance = this.RenderDistance,
                Lod1Distance = this.Lod1Distance,
                Lod = this.Lod,
                ViewDistance = this.ViewDistance,
                SmoothFarTerrain = this.SmoothFarTerrain,
                VerticalRenderDistance = this.VerticalRenderDistance,
                MaxChunkMeshesInRam = this.MaxChunkMeshesInRam,
                PlayerMoveSpeed = this.PlayerMoveSpeed,
                CanFly = this.CanFly,
                Difficulty = this.Difficulty,
                MouseSensitivity = this.MouseSensitivity,
                InvertMouseY = this.InvertMouseY,
                FieldOfView = this.FieldOfView,
                Seed = this.Seed,
                Worldtype = this.Worldtype,
                MapSize = this.MapSize,
                WrapWorld = this.WrapWorld,
                PlanetMap = this.PlanetMap,
                SaveDirectory = this.SaveDirectory,
                PlayerName = this.PlayerName,
                ServerAddress = this.ServerAddress,
                Trees = this.Trees,
                NaturalTrees = this.NaturalTrees,
                Caves = this.Caves,
                Ores = this.Ores,
                Lava = this.Lava,
                Structures = this.Structures,
                Landmarks = this.Landmarks,
                Caverns = this.Caverns,
                Biomes = this.Biomes,
                Water = this.Water,
                Fog = this.Fog,
                DayNight = this.DayNight,
                SeeThroughWater = this.SeeThroughWater,
                SkyGradient = this.SkyGradient,
                Clouds = this.Clouds,
                GrassDistance = this.GrassDistance,
                SunShadows = this.SunShadows,
                Antialiasing = this.Antialiasing,
                RenderScale = this.RenderScale,
                PerformanceTips = this.PerformanceTips,
                Glow = this.Glow,
                Shine = this.Shine,
                FilmGrain = this.FilmGrain,
                UiSize = this.UiSize,
                Sound = this.Sound,
                Music = this.Music,
                SoundVolume = this.SoundVolume,
                NodeEditorLink = this.NodeEditorLink,
                KeyBindings = new Dictionary<string, string>(this.KeyBindings),
                KeyboardFormat = this.KeyboardFormat,
                KeyboardIso = this.KeyboardIso,
                Language = this.Language,
                DisabledMods = this.DisabledMods,
                ModOrder = this.ModOrder,
                Weather = this.Weather,
                Npcs = this.Npcs,
                Hunger = this.Hunger,
                GiantsBreakBlocks = this.GiantsBreakBlocks,
                AutosaveSeconds = this.AutosaveSeconds,
                DayLengthSeconds = this.DayLengthSeconds,
                FrameRate = this.FrameRate,
                UpdateRate = this.UpdateRate,
                VSync = this.VSync
            };
        }
    }

    public void SetRenderDistance(int distance)
    {
        lock (_lock)
        {
            RenderDistance = Math.Max(MinimumRenderDistance, distance);
        }
        OnRenderDistanceChanged?.Invoke();
    }

    public const int MinLod1Distance = 4;
    public const int MaxLod1Distance = 40;

    public void SetLod1Distance(int distance)
    {
        lock (_lock)
        {
            Lod1Distance = Math.Clamp(distance, MinLod1Distance, MaxLod1Distance);
        }
    }

    public void SetGrassDistance(int blocks)
    {
        lock (_lock)
        {
            GrassDistance = Math.Clamp(blocks, 0, MaxGrassDistance);
        }
    }

    /// <summary>Takes the next lower number of samples there is.</summary>
    public void SetAntialiasing(int samples)
    {
        lock (_lock)
        {
            Antialiasing = 1 << System.Numerics.BitOperations.Log2((uint)Math.Clamp(samples, 1, MaxAntialiasing));
        }
    }

    public void SetRenderScale(int percent)
    {
        lock (_lock)
            RenderScale = Math.Clamp(percent, MinRenderScale, MaxRenderScale);
    }

    public void SetViewDistance(int blocks)
    {
        lock (_lock)
        {
            ViewDistance = Math.Clamp(blocks, MinViewDistance, MaxViewDistance);
        }
    }

    public void SetMaxChunkMeshesInRam(int size)
    {
        lock (_lock)
        {
            MaxChunkMeshesInRam = Math.Max(1, size);
        }
    }

    public void SetVerticalRenderDistance(int distance)
    {
        lock (_lock)
        {
            VerticalRenderDistance = Math.Max(MinimumRenderDistance, distance);
        }
        OnRenderDistanceChanged?.Invoke();
    }

    public void SetPlayerMoveSpeed(float speed)
    {
        lock (_lock)
        {
            PlayerMoveSpeed = Math.Max(0.1f, speed);
        }
    }

    public void SetSoundVolume(float volume)
    {
        if (!float.IsFinite(volume)) return;
        lock (_lock)
        {
            SoundVolume = Math.Clamp(volume, 0f, 1f);
        }
    }

    public void SetFieldOfView(float degrees)
    {
        if (!float.IsFinite(degrees)) return;
        lock (_lock)
        {
            FieldOfView = Math.Clamp(degrees, MinFieldOfView, MaxFieldOfView);
        }
    }

    public void SetMouseSensitivity(float sensitivity)
    {
        lock (_lock)
        {
            MouseSensitivity = Math.Max(0.01f, sensitivity);
        }
    }

    public void SetSeed(int seed)
    {
        lock (_lock)
        {
            Seed = seed;
        }
    }

    public void SetMapSize(int size)
    {
        lock (_lock)
        {
            MapSize = Math.Max(10, size);
        }
    }

    public void SetFrameRate(int newFrameRate)
    {
        lock (_lock)
        {
            FrameRate = newFrameRate;
        }
        OnFpsChanged?.Invoke(newFrameRate);
    }

    public void SetVSync(bool vsync)
    {
        lock (_lock)
        {
            VSync = vsync;
        }
        OnVSyncChanged?.Invoke(vsync);
    }
}
