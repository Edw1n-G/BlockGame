namespace EdwinCraft.Core.Settings;

// GameSettings holds every setting in one object for now. These views say who owns each one, so a server knows what
// to send and what to ignore, and code can ask for only the part it needs. Every public setting of GameSettings
// belongs to exactly one group (checked by SettingsGroupsTests): add a new setting to one of them.

/// <summary>
/// What a world is. What one chooses for a world is saved in world.json (<see cref="Persistence.WorldManifest"/>); the
/// other parts of the generator are in every world, also in one from before they existed. It is
/// the same for every player in it, so a server sends it to its clients. Terrain generation reads only this.
/// </summary>
public interface IWorldSettings
{
    int Seed { get; }
    /// <summary>The world graph (encoded FastNoise2 node tree).</summary>
    string Worldtype { get; }
    int MapSize { get; }
    bool WrapWorld { get; }
    /// <summary>Whether the world has a map of the whole planet; needs <see cref="WrapWorld"/> and the full size.</summary>
    bool PlanetMap { get; }
    bool Trees { get; }
    bool NaturalTrees { get; }
    bool Caves { get; }
    /// <summary>Ore veins (block files with an "ore" block) in stone.</summary>
    bool Ores { get; }
    /// <summary>Lava in deep caves (below TerrainGenerator.LavaLevel).</summary>
    bool Lava { get; }
    /// <summary>Houses and ruins (<c>Content/&lt;Namespace&gt;/Structures</c>) here and there.</summary>
    bool Structures { get; }
    /// <summary>Places to discover (structure files with <c>landmark</c>) where no house stands; needs <see cref="Structures"/>.</summary>
    bool Landmarks { get; }
    /// <summary>Large rooms deep in the rock with a way down from the surface (<c>Content/&lt;Namespace&gt;/Caverns</c>); needs <see cref="Caves"/>.</summary>
    bool Caverns { get; }
    bool Biomes { get; }
    bool Water { get; }
}

/// <summary>
/// Rules of a running game, chosen by whoever hosts it (later the server): clocks, weather, NPCs, saving, the tick
/// rate and how fast players fly. They change the simulation, so all players of a session share them.
/// </summary>
public interface ISessionRules
{
    bool DayNight { get; }
    float DayLengthSeconds { get; }
    bool Weather { get; }
    bool Npcs { get; }
    float AutosaveSeconds { get; }
    /// <summary>Simulation ticks per second.</summary>
    int UpdateRate { get; }
    float PlayerMoveSpeed { get; }
    /// <summary>Whether players may fly; without it they always walk. Kept with the world.</summary>
    bool CanFly { get; }
    /// <summary>How much the world hurts a walking player. Kept with the world.</summary>
    Difficulty Difficulty { get; }
    /// <summary>Whether walking players get hungry. Kept with the world.</summary>
    bool Hunger { get; }
    /// <summary>Whether giants break blocks and fell trees. Kept with the world.</summary>
    bool GiantsBreakBlocks { get; }
    /// <summary>Where worlds are saved; null saves nothing.</summary>
    string? SaveDirectory { get; }
}

/// <summary>
/// How much the world hurts: nothing at all, half as much, normally, or half again as much and wounds only heal by eating.
/// </summary>
public enum Difficulty { Peaceful, Easy, Normal, Hard }

/// <summary>Which blocks of keys a keyboard has: everything, no number pad, or only the main block.</summary>
public enum KeyboardFormat { Full, Tenkeyless, Sixty }

/// <summary>
/// One player's own choices: view distances, graphics, sound, input and developer tools. They never change the
/// simulation, so each client keeps its own (settings.json) and a server never needs them.
/// </summary>
public interface IClientSettings
{
    int RenderDistance { get; }
    int VerticalRenderDistance { get; }
    bool Lod { get; }
    int Lod1Distance { get; }
    int ViewDistance { get; }
    bool SmoothFarTerrain { get; }
    int MaxChunkMeshesInRam { get; }
    float MouseSensitivity { get; }
    bool InvertMouseY { get; }
    float FieldOfView { get; }
    bool Fog { get; }
    bool SeeThroughWater { get; }
    bool SkyGradient { get; }
    bool Clouds { get; }
    int GrassDistance { get; }
    bool SunShadows { get; }
    int Antialiasing { get; }
    /// <summary>Size of the picture of the world in percent of the window.</summary>
    int RenderScale { get; }
    bool PerformanceTips { get; }
    bool Glow { get; }
    bool Shine { get; }
    bool FilmGrain { get; }
    float UiSize { get; }
    bool Sound { get; }
    bool Music { get; }
    float SoundVolume { get; }
    int FrameRate { get; }
    bool VSync { get; }
    /// <summary>Live link to the FastNoise2 Node Editor (development tool, off by default).</summary>
    bool NodeEditorLink { get; }
    /// <summary>Own key bindings (action name to keys or mouse buttons).</summary>
    IReadOnlyDictionary<string, string> KeyBindings { get; }
    /// <summary>Size of the keyboard drawn on the controls page.</summary>
    KeyboardFormat KeyboardFormat { get; }
    /// <summary>ISO keyboard (Europe) instead of ANSI (US) on the controls page.</summary>
    bool KeyboardIso { get; }
    /// <summary>UI language (a file name in Content/&lt;namespace&gt;/Text); null for the system's.</summary>
    string? Language { get; }
    /// <summary>Name and server last typed in the join panel.</summary>
    string? PlayerName { get; }
    string? ServerAddress { get; }
    /// <summary>Mods the player switched off, and their own loading order.</summary>
    IReadOnlyList<string> DisabledMods { get; }
    IReadOnlyList<string> ModOrder { get; }
}
