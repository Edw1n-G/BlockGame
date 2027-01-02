using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EdwinCraft.Core.Content.Mods;

/// <summary>A folder of content with its manifest: the game's own or a mod's.</summary>
public sealed record ContentPack(ModManifest Manifest, string Folder, ModSettings Settings)
{
    public string Id => Manifest.Id;
}

/// <summary>One file of the content as the game sees it, after the changes of all mods.</summary>
public sealed class ContentFile
{
    internal ContentFile(string owner, string kind, string relative, string path) => (Namespace, Kind, Relative, Path, Source) = (owner, kind, relative, path, owner);

    /// <summary>The pack the file belongs to, whoever changed it.</summary>
    public string Namespace { get; }
    public string Kind { get; }
    /// <summary>Path below the kind's folder, with '/'.</summary>
    public string Relative { get; }
    /// <summary>The file on disk; for a JSON file that was changed, the original.</summary>
    public string Path { get; internal set; }
    /// <summary>File name without folder and extension.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Relative);
    /// <summary>The pack the file on disk comes from: the owner, or the mod that replaced it.</summary>
    internal string Source { get; set; } = "";
    internal string? Text { get; set; }

    public string ReadText() => Text ?? File.ReadAllText(Path);

    /// <summary>What <paramref name="parse"/> makes of the text; a mistake in it is told with the name of the file.</summary>
    public T Read<T>(Func<string, T> parse)
    {
        try { return parse(ReadText()); }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException) { throw new InvalidDataException($"{Kind}/{Relative}: {e.Message}", e); }
    }
}

/// <summary>Two mods that do not know each other want different things; the later one got its way.</summary>
/// <param name="What">What they disagree on: "core:stone properties/hardness".</param>
public sealed record ModConflict(string What, string Loser, string Winner);

/// <summary>A pack has a mistake that keeps it from being used.</summary>
public sealed class ModException(string mod, string message) : IOException(message)
{
    public string Mod { get; } = mod;
}

/// <summary>
/// The content of several packs in loading order, with every change they make to each other applied. A pack changes
/// another one's files with files of its own at <c>Changes/&lt;id&gt;/&lt;kind&gt;/...</c>: JSON as described in
/// <see cref="JsonChanges"/> (or <c>{ "remove": true }</c> for the whole file), any other file replaces the original.
/// </summary>
public sealed class ContentSet
{
    public const string ChangesFolder = "Changes";
    // Not content: the C# of a mod, and what it is made from.
    private static readonly HashSet<string> OtherFolders = [ChangesFolder, "Code", "Source"];
    private const string RemovedPath = "";

    // Kinds whose files have no namespace in the game: a later file of the same name replaces an earlier one.
    private static readonly HashSet<string> SharedNames = ["Biomes", "Caverns", "Characters", "Labyrinths", "Music", "Sounds", "Structures", "Trees"];
    private static readonly HashSet<string> ClientKinds = ["Keys", "Materials", "Music", "Sounds", "Text", "Textures", "Ui"], ServerKinds = ["Characters", "Smelting"];
    private static readonly HashSet<string> LookFields = ["name", "properties/scroll", "properties/wobble", "properties/smoothness", "properties/metal", "properties/tint", "properties/sound", "properties/hum"];

    private readonly List<ContentFile> _files = [];
    private readonly Dictionary<(string Owner, string Kind, string Relative), ContentFile> _byName = [];
    private readonly Dictionary<string, ContentFile> _changedByPath = new(StringComparer.Ordinal);
    private readonly HashSet<string> _removedBlocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(string Mod, string Path, string Value)>> _writes = [];
    private readonly List<ModConflict> _conflicts = [];
    private readonly List<(string Mod, string Text)> _warnings = [];
    private readonly ConcurrentDictionary<Type, Lazy<object>> _once = new();
    private readonly Dictionary<string, ContentPack> _packById = [];

    public IReadOnlyList<ContentPack> Packs { get; }
    public IReadOnlyList<ModConflict> Conflicts => _conflicts;
    /// <summary>Changes that found nothing to change, usually because the other mod is a different version.</summary>
    public IReadOnlyList<(string Mod, string Text)> Warnings => _warnings;

    /// <summary>Throws <see cref="ModException"/> when a pack has a mistake.</summary>
    public ContentSet(IReadOnlyList<ContentPack> packs)
    {
        Packs = packs;
        foreach (var pack in packs) _packById[pack.Id] = pack;
        foreach (var pack in packs)
        {
            string? at = null;
            try
            {
                foreach (string folder in Directory.EnumerateDirectories(at = pack.Folder).Order(StringComparer.Ordinal))
                    if (!OtherFolders.Contains(Path.GetFileName(folder)))
                        foreach (string path in FilesIn(folder)) Add(pack, Path.GetFileName(folder), folder, at = path);
            }
            catch (Exception e) when (IsMistake(e)) { throw new ModException(pack.Id, $"{Path.GetRelativePath(pack.Folder, at ?? pack.Folder)}: {e.Message}"); }
        }
        // Only now, so that it does not matter whether a mod changes a file or the one below it does.
        foreach (var pack in packs)
        {
            string changes = Path.Combine(pack.Folder, ChangesFolder);
            if (!Directory.Exists(changes)) continue;
            foreach (string target in Directory.EnumerateDirectories(changes).Order(StringComparer.Ordinal))
            {
                string id = Path.GetFileName(target).ToLowerInvariant();
                if (id != ContentFolders.CoreNamespace && !pack.Manifest.Names(id))
                    throw new ModException(pack.Id, $"{ChangesFolder}/{id}: {ModManifest.FileName} must name '{id}' under \"requires\" or \"optional\"");
                if (!_packById.ContainsKey(id)) continue; // An optional mod that is not there.
                foreach (string folder in Directory.EnumerateDirectories(target).Order(StringComparer.Ordinal))
                    foreach (string path in FilesIn(folder))
                        try { Change(pack, id, Path.GetFileName(folder), Relative(folder, path), path); }
                        catch (Exception e) when (IsMistake(e)) { throw new ModException(pack.Id, $"{Path.GetRelativePath(pack.Folder, path)}: {e.Message}"); }
            }
        }
        var left = _byName.Values.ToHashSet();
        _files.RemoveAll(file => !left.Contains(file));
    }

    // ArgumentException is what JsonNode has for a field that appears twice.
    private static bool IsMistake(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or InvalidOperationException;

    private static IEnumerable<string> FilesIn(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal);
    private static string Relative(string folder, string path) => Path.GetRelativePath(folder, path).Replace('\\', '/');
    private static bool IsJson(string path) => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);

    private void Add(ContentPack pack, string kind, string folder, string path)
    {
        Allow(pack, kind, change: false);
        var file = new ContentFile(pack.Id, kind, Relative(folder, path), path);
        if (IsJson(path) && pack.Settings.All.Count > 0) SetText(file, Filled(pack, path));
        _files.Add(file);
        _byName[(pack.Id, kind, file.Relative.ToLowerInvariant())] = file;
        if (pack.Id == ContentFolders.CoreNamespace) return;
        if (SharedNames.Contains(kind)) Write(pack, $"{kind}/{file.Relative.ToLowerInvariant()}", RemovedPath, path);
        else if (kind == "Blocks" && file.Relative == Blocks.BlockDefinitionLoader.RolesFileName && JsonChanges.Parse(file.ReadText()) is JsonObject roles)
            foreach (var (role, block) in roles) Write(pack, "roles", role.ToLowerInvariant(), block?.ToJsonString() ?? "null");
    }

    private static JsonNode? Filled(ContentPack pack, string path) => pack.Settings.Fill(JsonChanges.Parse(File.ReadAllText(path)));

    private void SetText(ContentFile file, JsonNode? node)
    {
        file.Text = node?.ToJsonString() ?? "null";
        _changedByPath[Path.GetFullPath(file.Path)] = file;
    }

    private void Change(ContentPack pack, string target, string kind, string relative, string path)
    {
        Allow(pack, kind, change: true);
        var key = (target, kind, relative.ToLowerInvariant());
        string what = kind == "Blocks" ? $"{target}:{Path.GetFileNameWithoutExtension(relative).ToLowerInvariant()}" : $"{target} {kind}/{relative}";
        if (kind == "Text") throw new InvalidDataException("texts are replaced by the same key in the mod's own Text folder");
        if (!_byName.TryGetValue(key, out var file))
        {
            // Gone because of another mod is a contradiction, never there at all a hint at a wrong version.
            if (_writes.ContainsKey(what)) Write(pack, what, RemovedPath, "changed", keeps: true);
            else _warnings.Add((pack.Id, $"{what} does not exist"));
            return;
        }
        if (!IsJson(path))
        {
            (file.Path, file.Source) = (path, pack.Id);
            Write(pack, what, RemovedPath, path);
            return;
        }
        var change = Filled(pack, path);
        if (change is JsonObject { Count: 1 } whole && whole["remove"] is JsonValue all && all.GetValueKind() == JsonValueKind.True)
        {
            if (pack.Manifest.Side == ModSide.Client) throw new InvalidDataException("a client mod cannot remove anything");
            Write(pack, what, RemovedPath, "null");
            _byName.Remove(key);
            if (kind == "Blocks") _removedBlocks.Add(what);
            return;
        }
        SetText(file, JsonChanges.Apply(JsonChanges.Parse(file.ReadText()), change, new JsonChanges.Report(
            (at, value) =>
            {
                if (pack.Manifest.Side == ModSide.Client && kind == "Blocks" && !(LookFields.Contains(at) || at == "textures" || at.StartsWith("textures/")))
                    throw new InvalidDataException($"a client mod cannot change '{at}', only how a block looks and sounds");
                Write(pack, what, at, value);
            },
            missed => _warnings.Add((pack.Id, $"{what}: nothing fits {missed}")))));
    }

    // What only one side has must not change what both sides work out for themselves.
    private static void Allow(ContentPack pack, string kind, bool change)
    {
        bool allowed = pack.Manifest.Side switch
        {
            ModSide.Client => ClientKinds.Contains(kind) || change && kind == "Blocks",
            ModSide.Server => ServerKinds.Contains(kind),
            _ => true
        };
        if (!allowed) throw new InvalidDataException($"a mod with \"side\": \"{pack.Manifest.Side.ToString().ToLowerInvariant()}\" cannot {(change ? "change" : "have")} {kind}");
    }

    private void Write(ContentPack pack, string what, string path, string value, bool keeps = false)
    {
        if (!_writes.TryGetValue(what, out var writes)) _writes[what] = writes = [];
        foreach (var (mod, at, other) in writes)
        {
            // One changes the whole, the other a part of it, or both the same thing.
            if (mod == pack.Id || other == value || !(at == path || at == RemovedPath || path == RemovedPath || at.StartsWith(path + "/") || path.StartsWith(at + "/"))) continue;
            if (ComesAfter(pack.Id, mod)) continue;
            var conflict = new ModConflict(path.Length > at.Length ? $"{what} {path}" : $"{what} {at}".TrimEnd(), keeps ? pack.Id : mod, keeps ? mod : pack.Id);
            if (!_conflicts.Contains(conflict)) _conflicts.Add(conflict);
        }
        if (!keeps) writes.Add((pack.Id, path, value));
    }

    // Whether a mod names the other one, directly or through mods it names: then it knows what it replaces.
    private bool ComesAfter(string mod, string other)
    {
        var seen = new HashSet<string>();
        var open = new Stack<string>([mod]);
        while (open.TryPop(out string? id))
            if (seen.Add(id) && _packById.TryGetValue(id, out var pack))
                foreach (var (named, _) in pack.Manifest.After)
                {
                    if (named == other) return true;
                    open.Push(named);
                }
        return false;
    }

    /// <summary>The files of a kind that have this extension, pack by pack in loading order and by path within one.</summary>
    public IEnumerable<ContentFile> Files(string kind, string extension = ".json") =>
        _files.Where(f => f.Kind == kind && Path.GetExtension(f.Relative).Equals(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>The files with this name (and extension), the one that counts first.</summary>
    public IEnumerable<ContentFile> Named(string kind, string fileName) =>
        _files.Where(f => f.Kind == kind && f.Relative.Equals(fileName, StringComparison.Ordinal)).Reverse();

    /// <summary>What a file on disk says after all changes, for files that others name by their path.</summary>
    public string ReadText(string path) => _changedByPath.TryGetValue(Path.GetFullPath(path), out var file) ? file.ReadText() : File.ReadAllText(path);

    /// <summary>Whether a mod took this block away, or the one it is a slab or stairs of. Other blocks may still name it.</summary>
    public bool IsRemovedBlock(string name) => _removedBlocks.Contains(name)
        || _removedBlocks.Any(gone => name.StartsWith(gone, StringComparison.Ordinal) && (name[gone.Length..].StartsWith("_slab") || name[gone.Length..].StartsWith("_stairs")));

    /// <summary>Keeps what <paramref name="load"/> makes of this content, for as long as the content is in use.</summary>
    public T Once<T>(Func<T> load) where T : class => (T)_once.GetOrAdd(typeof(T), _ => new Lazy<object>(load)).Value;
}
