using System.Text.Json;

namespace EdwinCraft.Core.Settings;

/// <summary>
/// The user-facing settings that persist between runs (<c>settings.json</c> next to the saves
/// folder). Engine internals stay at their defaults; the world graph is stored only when it is
/// not the built-in one, so a changed default still reaches users who never picked another. Unknown or missing
/// fields keep the defaults, and values go through the clamping setters.
/// </summary>
public sealed record UserSettings
{
    public int RenderDistance { get; init; }
    public int VerticalRenderDistance { get; init; }
    public bool Lod { get; init; }
    public int Lod1Distance { get; init; }
    public int ViewDistance { get; init; }
    public bool SmoothFarTerrain { get; init; }
    public float PlayerMoveSpeed { get; init; }
    public float MouseSensitivity { get; init; }
    public float FieldOfView { get; init; }
    public bool InvertMouseY { get; init; }
    public int Seed { get; init; }
    public bool Fog { get; init; }
    public bool DayNight { get; init; }
    public bool SeeThroughWater { get; init; }
    public bool SkyGradient { get; init; }
    public bool Clouds { get; init; }
    public int GrassDistance { get; init; }
    public bool SunShadows { get; init; }
    public int Antialiasing { get; init; }
    public int RenderScale { get; init; }
    public bool PerformanceTips { get; init; }
    public bool Glow { get; init; }
    public bool Shine { get; init; }
    public bool RetroLook { get; init; }
    public bool FilmGrain { get; init; }
    public float UiSize { get; init; }
    public bool Sound { get; init; }
    public bool Music { get; init; }
    public float SoundVolume { get; init; }
    public bool Weather { get; init; }
    /// <summary>Null in files written before NPCs existed; those keep the default (on).</summary>
    public bool? Npcs { get; init; }
    public int FrameRate { get; init; }
    public bool VSync { get; init; }
    public bool WrapWorld { get; init; }
    /// <summary>A custom world graph (encoded node tree); null for <see cref="GameSettings.DefaultWorldtype"/>.</summary>
    public string? Worldtype { get; init; }
    /// <summary>Own key bindings; null when the player kept the defaults.</summary>
    public Dictionary<string, string>? KeyBindings { get; init; }
    public KeyboardFormat KeyboardFormat { get; init; }
    public bool KeyboardIso { get; init; }
    /// <summary>UI language; null when the player has not chosen one.</summary>
    public string? Language { get; init; }

    /// <summary>Ids of mods switched off, and the wanted loading order; null for none.</summary>
    public IReadOnlyList<string>? DisabledMods { get; init; }
    public IReadOnlyList<string>? ModOrder { get; init; }

    /// <summary>What was last typed to join a server; null when nobody did.</summary>
    public string? PlayerName { get; init; }
    public string? ServerAddress { get; init; }

    public const string FileName = "settings.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Default location: the parent folder of <see cref="GameSettings.DefaultSaveDirectory"/>.</summary>
    public static string DefaultPath =>
        Path.Combine(Path.GetDirectoryName(GameSettings.DefaultSaveDirectory)!, FileName);

    public static UserSettings From(GameSettings s) => new()
    {
        RenderDistance = s.RenderDistance, VerticalRenderDistance = s.VerticalRenderDistance,
        Lod = s.Lod, Lod1Distance = s.Lod1Distance, ViewDistance = s.ViewDistance, SmoothFarTerrain = s.SmoothFarTerrain, PlayerMoveSpeed = s.PlayerMoveSpeed,
        MouseSensitivity = s.MouseSensitivity, FieldOfView = s.FieldOfView, InvertMouseY = s.InvertMouseY, Seed = s.Seed, Fog = s.Fog, DayNight = s.DayNight,
        SeeThroughWater = s.SeeThroughWater, SkyGradient = s.SkyGradient, Clouds = s.Clouds, GrassDistance = s.GrassDistance, SunShadows = s.SunShadows, Antialiasing = s.Antialiasing, RenderScale = s.RenderScale, PerformanceTips = s.PerformanceTips, Glow = s.Glow, Shine = s.Shine, RetroLook = s.RetroLook, FilmGrain = s.FilmGrain, UiSize = s.UiSize, Sound = s.Sound, Music = s.Music, SoundVolume = s.SoundVolume, Weather = s.Weather, Npcs = s.Npcs, FrameRate = s.FrameRate, VSync = s.VSync, WrapWorld = s.WrapWorld,
        Worldtype = s.Worldtype == GameSettings.DefaultWorldtype ? null : s.Worldtype,
        KeyBindings = s.KeyBindings.Count == 0 ? null : new Dictionary<string, string>(s.KeyBindings),
        KeyboardFormat = s.KeyboardFormat, KeyboardIso = s.KeyboardIso,
        Language = s.Language,
        DisabledMods = s.DisabledMods.Count == 0 ? null : s.DisabledMods, ModOrder = s.ModOrder.Count == 0 ? null : s.ModOrder,
        PlayerName = s.PlayerName, ServerAddress = s.ServerAddress
    };

    public void ApplyTo(GameSettings s)
    {
        s.SetRenderDistance(RenderDistance);
        s.SetVerticalRenderDistance(VerticalRenderDistance);
        s.Lod = Lod;
        s.SetLod1Distance(Lod1Distance);
        s.SetViewDistance(ViewDistance);
        s.SmoothFarTerrain = SmoothFarTerrain;
        if (float.IsFinite(PlayerMoveSpeed)) s.SetPlayerMoveSpeed(PlayerMoveSpeed);
        if (float.IsFinite(MouseSensitivity)) s.SetMouseSensitivity(MouseSensitivity);
        s.SetFieldOfView(FieldOfView);
        s.InvertMouseY = InvertMouseY;
        s.SetSeed(Seed);
        s.Fog = Fog;
        s.DayNight = DayNight;
        s.SeeThroughWater = SeeThroughWater;
        s.SkyGradient = SkyGradient;
        s.Clouds = Clouds;
        s.SetGrassDistance(GrassDistance);
        s.SunShadows = SunShadows;
        s.SetAntialiasing(Antialiasing);
        s.SetRenderScale(RenderScale);
        s.PerformanceTips = PerformanceTips;
        s.Glow = Glow;
        s.Shine = Shine;
        s.RetroLook = RetroLook;
        s.FilmGrain = FilmGrain;
        s.SetUiSize(UiSize);
        s.Sound = Sound;
        s.Music = Music;
        s.SetSoundVolume(SoundVolume);
        s.Weather = Weather;
        s.Npcs = Npcs ?? true;
        if (FrameRate > 0) s.SetFrameRate(FrameRate);
        s.SetVSync(VSync);
        s.WrapWorld = WrapWorld;
        // A tree that no longer decodes (hand-edited file, other FastNoise2 version) keeps the default.
        s.Worldtype = Terrain.Generation.Noise.NoiseCalculator.IsValidNodeTree(Worldtype) ? Worldtype! : GameSettings.DefaultWorldtype;
        s.KeyBindings = KeyBindings is { } keys ? new Dictionary<string, string>(keys) : new Dictionary<string, string>();
        s.KeyboardFormat = Enum.IsDefined(KeyboardFormat) ? KeyboardFormat : KeyboardFormat.Full;
        s.KeyboardIso = KeyboardIso;
        s.Language = string.IsNullOrWhiteSpace(Language) ? null : Language;
        s.DisabledMods = DisabledMods ?? [];
        s.ModOrder = ModOrder ?? [];
        s.PlayerName = PlayerName;
        s.ServerAddress = ServerAddress;
    }

    /// <summary>
    /// Writes only the key bindings and keyboard picture of <paramref name="s"/> into the file and keeps the rest of it.
    /// Unlike a full save this is safe in the middle of a game, when seed and world graph can be a server's.
    /// </summary>
    public static bool TrySaveControls(GameSettings s, string path)
    {
        var current = From(s);
        return ((TryLoad(path) ?? From(new GameSettings())) with
        {
            KeyBindings = current.KeyBindings, KeyboardFormat = current.KeyboardFormat, KeyboardIso = current.KeyboardIso,
        }).TrySave(path);
    }

    /// <summary>Loads settings over a copy of the defaults; returns null when the file is missing or unreadable.</summary>
    public static UserSettings? TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            // Start from the defaults so fields missing in older files keep their default values.
            var defaults = JsonSerializer.SerializeToNode(From(new GameSettings()), Options)!.AsObject();
            var stored = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))?.AsObject();
            if (stored == null) return null;
            foreach (var (key, value) in stored)
                if (defaults.ContainsKey(key)) defaults[key] = value?.DeepClone();
            return defaults.Deserialize<UserSettings>(Options);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Writes atomically (temporary file, then move). Returns false on I/O failure.</summary>
    public bool TrySave(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
