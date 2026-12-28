using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdwinCraft.Core.Content.Mods;

/// <summary>Where a mod runs. A single-player game is both sides at once and runs every mod.</summary>
public enum ModSide
{
    /// <summary>The server and every player need it, in the same version.</summary>
    Both,
    /// <summary>Only for the player who has it: looks, sounds, texts.</summary>
    Client,
    /// <summary>Only for the server; players join without it.</summary>
    Server
}

/// <summary>What a mod says about itself in <c>mod.json</c>.</summary>
/// <param name="Id">Its namespace: blocks are called <c>id:name</c>. Lowercase letters, digits, '_' and '-'.</param>
/// <param name="Requires">Mods it cannot do without. It is loaded after them and may change what they add.</param>
/// <param name="Optional">Mods it is loaded after when they are there, and may change then.</param>
/// <param name="WithoutFeatures">Features of the game, or of mods it names, that it switches off: "core:fishing".</param>
/// <param name="Code">The assembly with its features for the game, relative to the mod's folder: "Code/MyMod.dll"; null for none.</param>
/// <param name="ServerCode">The one with its features for the dedicated server.</param>
public sealed record ModManifest(string Id, string Name, ModVersion Version, IReadOnlyList<string> Authors, string Description, ModSide Side,
    IReadOnlyDictionary<string, VersionRange> Requires, IReadOnlyDictionary<string, VersionRange> Optional, IReadOnlyList<string> WithoutFeatures,
    string? Code = null, string? ServerCode = null)
{
    public const string FileName = "mod.json";
    private static readonly Dictionary<string, VersionRange> None = [];

    /// <summary>The mods this one names, whether it needs them or not.</summary>
    public IEnumerable<KeyValuePair<string, VersionRange>> After => Requires.Concat(Optional);
    public bool Names(string id) => Requires.ContainsKey(id) || Optional.ContainsKey(id);

    private sealed class ManifestFile
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Version { get; set; }
        public List<string>? Authors { get; set; }
        public string? Description { get; set; }
        public ModSide Side { get; set; }
        public Dictionary<string, VersionRange>? Requires { get; set; }
        public Dictionary<string, VersionRange>? Optional { get; set; }
        public List<string>? WithoutFeatures { get; set; }
        public string? Code { get; set; }
        public string? ServerCode { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        // A misspelled "requires" must not go unnoticed.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <summary>The game's own pack. Its version is that of the game, which mods can ask for like for that of another mod.</summary>
    public static ModManifest OfCore(string folder)
    {
        string path = Path.Combine(folder, FileName);
        return File.Exists(path) ? Parse(File.ReadAllText(path), isCore: true) : Plain(ContentFolders.CoreNamespace);
    }

    /// <summary>A content folder without a mod.json.</summary>
    public static ModManifest Plain(string id) => new(id, id, new ModVersion("0"), [], "", ModSide.Both, None, None, []);

    /// <summary>Throws <see cref="InvalidDataException"/> saying what is wrong.</summary>
    public static ModManifest Parse(string json, bool isCore = false)
    {
        ManifestFile file;
        try { file = JsonSerializer.Deserialize<ManifestFile>(json, JsonOptions) ?? throw new InvalidDataException("empty file"); }
        catch (JsonException e) { throw new InvalidDataException(e.Message, e); }
        string id = file.Id ?? "";
        if (!IsId(id)) throw new InvalidDataException($"\"id\" must be 2 to 40 lowercase letters, digits, '_' or '-', not '{id}'");
        if (id == ContentFolders.CoreNamespace != isCore) throw new InvalidDataException("the id 'core' belongs to the game");
        if (!ModVersion.TryParse(file.Version, out var version)) throw new InvalidDataException($"\"version\" must be numbers like 1.2.0, not '{file.Version}'");
        var requires = file.Requires ?? None;
        var optional = file.Optional ?? None;
        foreach (string other in requires.Keys.Concat(optional.Keys))
            if (!IsId(other) || other == id) throw new InvalidDataException($"'{other}' is no other mod's id");
        if (requires.Keys.FirstOrDefault(optional.ContainsKey) is { } twice) throw new InvalidDataException($"'{twice}' is both required and optional");
        var without = file.WithoutFeatures ?? [];
        foreach (string feature in without)
            if (feature?.Split(':') is not [var owner, { Length: > 0 }] || owner != ContentFolders.CoreNamespace && !requires.ContainsKey(owner) && !optional.ContainsKey(owner))
                throw new InvalidDataException($"\"withoutFeatures\": '{feature}' must be like 'core:fishing', of the game or of a mod under \"requires\" or \"optional\"");
        foreach (string? code in new[] { file.Code, file.ServerCode })
            if (code != null && (!code.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(code) || code.Split('/', '\\').Contains("..")))
                throw new InvalidDataException($"'{code}' must be a .dll inside the mod's folder, like \"Code/MyMod.dll\"");
        return new ModManifest(id, string.IsNullOrWhiteSpace(file.Name) ? id : file.Name.Trim(), version, file.Authors ?? [], file.Description?.Trim() ?? "", file.Side, requires, optional, without,
            file.Code, file.ServerCode);
    }

    private static bool IsId(string id) => id.Length is >= 2 and <= 40 && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');
}
