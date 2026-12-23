using System.Text.Json;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// <c>world.json</c> in a world's save folder: everything that shapes the world's terrain and its shared state, so a
/// world always reopens the way it was created, whatever the start menu shows now. The folder name (seed plus a hash
/// of the graph) only finds the world; this file describes it. Worlds saved before the file existed get one, from the
/// settings of the session that opens them, on their next save.
/// </summary>
public sealed record WorldManifest
{
    public const string FileName = "world.json";
    /// <summary>Format version; raise it when a field changes meaning.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    /// <summary>What the player calls the world; null for no name.</summary>
    public string? Name { get; init; }
    public int Seed { get; init; }
    /// <summary>The full encoded FastNoise2 node tree (the folder name only holds its hash).</summary>
    public string Worldtype { get; init; } = "";
    public int MapSize { get; init; }
    /// <summary>Planet world: crossing the border leads to the opposite side.</summary>
    public bool WrapWorld { get; init; }
    public bool Trees { get; init; }
    /// <summary>Mesh trees that grow and can be felled instead of block trees; null in worlds made before them, which get them too (their unedited chunks are generated again without block trees).</summary>
    public bool? NaturalTrees { get; init; }
    public bool Caves { get; init; }
    /// <summary>Ore veins; missing (null) in worlds made before ores existed, which stay without them.</summary>
    public bool? Ores { get; init; }
    /// <summary>Lava in deep caves; null in worlds made before lava existed, which stay without it.</summary>
    public bool? Lava { get; init; }
    /// <summary>Houses and ruins; null in worlds made before they existed, which stay without them.</summary>
    public bool? Structures { get; init; }
    /// <summary>Null in worlds from before landmarks existed: they stay without them.</summary>
    public bool? Landmarks { get; init; }
    /// <summary>Large caverns; null in worlds made before them, which stay without them.</summary>
    public bool? Caverns { get; init; }
    public bool Biomes { get; init; }
    /// <summary>The biomes from savanna on; null in worlds made before them, which keep the first five.</summary>
    public bool? MoreBiomes { get; init; }
    public bool Water { get; init; }
    /// <summary>Whether players may fly; null in worlds made before one could choose, where they may.</summary>
    public bool? CanFly { get; init; }
    /// <summary>Null in worlds made before one could choose, which are normal.</summary>
    public Difficulty? Difficulty { get; init; }
    /// <summary>Whether players get hungry; null in worlds made before one could choose, where they do.</summary>
    public bool? Hunger { get; init; }
    /// <summary>World time of day (see DayCycle), shared by everyone in the world.</summary>
    public float? TimeOfDay { get; init; }
    /// <summary>Seconds on the weather clock, so rain continues where it stopped.</summary>
    public double? WeatherSeconds { get; init; }
    public DateTime CreatedUtc { get; init; }

    /// <summary>Describes the world a session with these settings generates.</summary>
    public static WorldManifest From(GameSettings settings, float? timeOfDay = null, double? weatherSeconds = null, DateTime? createdUtc = null) => new()
    {
        Seed = settings.Seed,
        Worldtype = settings.Worldtype,
        MapSize = settings.MapSize,
        WrapWorld = settings.WrapWorld,
        Trees = settings.Trees,
        NaturalTrees = settings.NaturalTrees,
        Caves = settings.Caves,
        Ores = settings.Ores,
        Lava = settings.Lava,
        Structures = settings.Structures,
        Landmarks = settings.Landmarks,
        Caverns = settings.Caverns,
        Biomes = settings.Biomes,
        MoreBiomes = settings.MoreBiomes,
        Water = settings.Water,
        CanFly = settings.CanFly,
        Difficulty = settings.Difficulty,
        Hunger = settings.Hunger,
        TimeOfDay = timeOfDay,
        WeatherSeconds = weatherSeconds,
        CreatedUtc = createdUtc ?? DateTime.UtcNow
    };

    /// <summary>
    /// Makes <paramref name="settings"/> generate this world again: map size, wrap-around and the generation toggles.
    /// Seed and graph already match, since they pick the folder.
    /// </summary>
    public void ApplyTo(GameSettings settings)
    {
        if (MapSize > 0) settings.SetMapSize(MapSize);
        settings.WrapWorld = WrapWorld;
        settings.Trees = Trees;
        settings.NaturalTrees = NaturalTrees ?? true;
        settings.Caves = Caves;
        settings.Ores = Ores ?? false;
        settings.Lava = Lava ?? false;
        settings.Structures = Structures ?? false;
        settings.Landmarks = Landmarks ?? false;
        settings.Caverns = Caverns ?? false;
        settings.Biomes = Biomes;
        settings.MoreBiomes = MoreBiomes ?? false;
        settings.Water = Water;
        settings.CanFly = CanFly ?? true;
        settings.Difficulty = Difficulty is { } known && Enum.IsDefined(known) ? known : Settings.Difficulty.Normal;
        settings.Hunger = Hunger ?? true;
    }

    /// <summary>
    /// Switches on what <see cref="ApplyTo"/> leaves out of worlds made before it existed. No menu offers these, so a
    /// new world has them all, whichever world was open before.
    /// </summary>
    public static void UseEveryFeature(GameSettings settings) =>
        settings.NaturalTrees = settings.Ores = settings.Lava = settings.Structures = settings.Landmarks = settings.Caverns = settings.MoreBiomes = true;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Loads the manifest, or null when it and the version before it are missing, unreadable or from a newer format.</summary>
    public static WorldManifest? TryLoad(string worldDirectory)
    {
        try
        {
            return SafeFile.Read(Path.Combine(worldDirectory, FileName), Read);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        static WorldManifest? Read(Stream stream)
        {
            var manifest = JsonSerializer.Deserialize<WorldManifest>(stream, Options);
            if (manifest == null || manifest.Version > CurrentVersion) return null;
            return manifest with
            {
                TimeOfDay = manifest.TimeOfDay is { } t && float.IsFinite(t) ? t - MathF.Floor(t) : null,
                WeatherSeconds = manifest.WeatherSeconds is { } w && double.IsFinite(w) && w >= 0 ? w : null
            };
        }
    }

    /// <summary>Writes the manifest safely (see <see cref="SafeFile"/>). Returns false on I/O failure.</summary>
    public bool TrySave(string worldDirectory)
    {
        try
        {
            Directory.CreateDirectory(worldDirectory);
            SafeFile.Write(Path.Combine(worldDirectory, FileName), stream => JsonSerializer.Serialize(stream, this, Options));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
