namespace EdwinCraft.Core.Content.Mods;

/// <summary>Why a mod is not loaded.</summary>
public enum ModProblemKind
{
    /// <summary>A file of it is wrong; the argument says which and why.</summary>
    Broken,
    /// <summary>Another folder has the same id (argument).</summary>
    Duplicate,
    /// <summary>It needs a mod (id, versions) that is not there.</summary>
    Missing,
    /// <summary>It needs a mod (id) that is there but not loaded.</summary>
    NotLoaded,
    /// <summary>A mod it names (id, versions, version found) has a version it does not work with.</summary>
    WrongVersion,
    /// <summary>It and others (ids) all want to be loaded after each other.</summary>
    Circle
}

public sealed record ModProblem(ModProblemKind Kind, params string[] Args)
{
    /// <summary>In English, for logs.</summary>
    public override string ToString() => Kind switch
    {
        ModProblemKind.Broken => Args[0],
        ModProblemKind.Duplicate => $"another folder has the same id '{Args[0]}'",
        ModProblemKind.Missing => $"needs the mod '{Args[0]}' {Args[1]}".TrimEnd(),
        ModProblemKind.NotLoaded => $"needs the mod '{Args[0]}', which is not loaded",
        ModProblemKind.WrongVersion => $"works with '{Args[0]}' {Args[1]}, not {Args[2]}",
        _ => $"a circle of mods that all want to be loaded after each other: {Args[0]}"
    };
}

/// <summary>A mod folder that was found, loaded or not.</summary>
public sealed class ModEntry
{
    internal ModEntry(string folder, ModManifest manifest, ModSettings settings) => (Folder, Manifest, Settings) = (folder, manifest, settings);

    public string Folder { get; }
    public ModManifest Manifest { get; }
    public ModSettings Settings { get; }
    public string Id => Manifest.Id;
    /// <summary>False when the player switched it off.</summary>
    public bool Enabled { get; internal set; } = true;
    /// <summary>False when it has no place on this side (a client mod on a server).</summary>
    public bool ForThisSide { get; internal set; } = true;
    public ModProblem? Problem { get; internal set; }
    public IReadOnlyList<string> Warnings { get; internal set; } = [];
    public bool Loaded { get; internal set; }
    internal ModCode? Loader { get; set; }
    /// <summary>The mod's C# for this side; null for none.</summary>
    public System.Reflection.Assembly? Code => Loaded ? Loader?.Main : null;

    /// <summary>Tells the player, on the page "Mods", what went wrong while a world was open.</summary>
    public void Warn(string text)
    {
        if (!Warnings.Contains(text)) Warnings = [.. Warnings, text];
    }

    internal bool Wanted => Enabled && ForThisSide && Problem == null;
}

/// <summary>Which mods to load, and how.</summary>
/// <param name="Folder">Folder with one folder per mod; null for none.</param>
/// <param name="SettingsFolder">Where the players' choices for the mods' settings are, one file per mod; null for the defaults.</param>
/// <param name="Disabled">Ids of the mods that are switched off.</param>
/// <param name="Order">Ids in the order the player wants, as far as the mods' own wishes allow it; others follow by id.</param>
public sealed record ModOptions(string? Folder = null, string? SettingsFolder = null, IReadOnlyCollection<string>? Disabled = null, IReadOnlyList<string>? Order = null,
    bool DedicatedServer = false)
{
    private static string Home => Path.GetDirectoryName(Settings.GameSettings.DefaultSaveDirectory)!;
    /// <summary>Where players put mods: beside the saves, so that an update of the game leaves them alone.</summary>
    public static string PlayerFolder => Path.Combine(Home, "mods");

    /// <summary>The player's mods with their choices.</summary>
    public static ModOptions ForPlayer(Settings.GameSettings settings) =>
        new(PlayerFolder, Path.Combine(Home, "mod-settings"), settings.DisabledMods, settings.ModOrder);
}

/// <summary>
/// All mods that were found, put in order, and the content that comes of it. A mod with a mistake is left out with its
/// reason, and so are those that need it; the rest is loaded.
/// </summary>
public sealed class ModSet
{
    public ContentSet Content { get; }
    /// <summary>All mods: the loaded ones in loading order, then the others by id.</summary>
    public IReadOnlyList<ModEntry> Mods { get; }

    private readonly string? _settingsFolder;

    private ModSet(ContentSet content, IReadOnlyList<ModEntry> mods, string? settingsFolder) => (Content, Mods, _settingsFolder) = (content, mods, settingsFolder);

    /// <summary>
    /// Writes what the player chose for this mod's settings. The content in use keeps the old values until the mods are
    /// loaded again. False (and logged) when it cannot be written.
    /// </summary>
    public bool TrySaveSettings(ModEntry mod)
    {
        if (_settingsFolder == null) return false;
        try
        {
            mod.Settings.SaveChoices(ChoicesPath(_settingsFolder, mod.Id));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Mods] Could not save the settings of {mod.Id}: {e.Message}");
            return false;
        }
    }

    private static string ChoicesPath(string folder, string id) => Path.Combine(folder, id + ".json");

    /// <param name="check">Tries to use the content and throws when something in it is wrong.</param>
    public static ModSet Load(string root, ModOptions options, Action<ContentSet>? check = null)
    {
        var core = Directory.Exists(root) ? Directory.EnumerateDirectories(root)
            .Where(folder => Path.GetFileName(folder).Equals(ContentFolders.CoreNamespace, StringComparison.OrdinalIgnoreCase))
            .Select(folder => new ContentPack(ModManifest.OfCore(folder), folder, ModSettings.None)).Take(1).ToArray() : [];
        var mods = Find(root, options);
        var game = core.Length > 0 ? core[0].Manifest.Version : new ModVersion("0");
        foreach (var mod in mods.Where(m => m.Wanted)) mod.Problem = WrongGame(mod, game);
        while (true)
        {
            var ordered = Resolve(mods, options.Order ?? []);
            if (!LoadCode(ordered, options.DedicatedServer)) continue;
            var packs = core.Concat(ordered.Select(m => new ContentPack(m.Manifest, m.Folder, m.Settings))).ToList();
            try
            {
                var content = new ContentSet(packs);
                if (ordered.Count > 0) check?.Invoke(content);
                foreach (var mod in mods)
                {
                    mod.Loaded = ordered.Contains(mod);
                    mod.Warnings = [.. content.Warnings.Where(w => w.Mod == mod.Id).Select(w => w.Text)];
                }
                return new ModSet(content, [.. ordered, .. mods.Except(ordered).OrderBy(m => m.Id, StringComparer.Ordinal)], options.SettingsFolder);
            }
            catch (ModException e) when (ordered.Find(m => m.Id == e.Mod) is { } mod) { mod.Problem = new(ModProblemKind.Broken, e.Message); }
            catch (Exception) when (ordered.Count > 0)
            {
                // Whoever it is: the first one with which it goes wrong. Without any mod it must work.
                int before = ordered.Count(m => m.Wanted);
                for (int count = 0; count <= ordered.Count; count++)
                    try { check?.Invoke(new ContentSet([.. packs.Take(core.Length + count)])); }
                    catch (Exception e) when (count > 0)
                    {
                        ordered[count - 1].Problem = new(ModProblemKind.Broken, e.Message);
                        break;
                    }
                if (ordered.Count(m => m.Wanted) == before) throw;
            }
        }
    }

    private static List<ModEntry> Find(string root, ModOptions options)
    {
        var mods = new List<ModEntry>();
        // Beside Core lie the mods of somebody who works on the game itself; there mod.json may be missing.
        if (Directory.Exists(root))
            foreach (string folder in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
                if (!Path.GetFileName(folder).Equals(ContentFolders.CoreNamespace, StringComparison.OrdinalIgnoreCase)) mods.Add(Read(folder, needsManifest: false));
        if (options.Folder is { } modFolder && Directory.Exists(modFolder))
            foreach (string folder in Directory.EnumerateDirectories(modFolder).Order(StringComparer.Ordinal))
                if (!Path.GetFileName(folder).StartsWith('.')) mods.Add(Read(folder, needsManifest: true));
        var byId = new Dictionary<string, ModEntry>();
        foreach (var mod in mods)
        {
            mod.Enabled = options.Disabled?.Contains(mod.Id) != true;
            mod.ForThisSide = !(options.DedicatedServer && mod.Manifest.Side == ModSide.Client);
            if (mod.Problem == null && !byId.TryAdd(mod.Id, mod)) mod.Problem = new(ModProblemKind.Duplicate, mod.Id);
            if (options.SettingsFolder is { } settings && mod.Problem == null) mod.Settings.LoadChoices(ChoicesPath(settings, mod.Id));
        }
        return mods;
    }

    private static ModEntry Read(string folder, bool needsManifest)
    {
        string id = Path.GetFileName(folder).ToLowerInvariant(), manifest = Path.Combine(folder, ModManifest.FileName), settings = Path.Combine(folder, ModSettings.FileName);
        try
        {
            if (needsManifest && !File.Exists(manifest)) throw new InvalidDataException("the file is missing");
            var said = File.Exists(manifest) ? ModManifest.Parse(File.ReadAllText(manifest)) : ModManifest.Plain(id);
            return new ModEntry(folder, said, File.Exists(settings) ? ModSettings.Parse(File.ReadAllText(settings)) : ModSettings.None);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            string text = e.Message.StartsWith(ModSettings.FileName) ? e.Message : $"{ModManifest.FileName}: {e.Message}";
            return new ModEntry(folder, ModManifest.Plain(id), ModSettings.None) { Problem = new(ModProblemKind.Broken, text) };
        }
    }

    /// <summary>The mods that can be loaded, in order. Those that cannot get their <see cref="ModEntry.Problem"/>.</summary>
    private static List<ModEntry> Resolve(List<ModEntry> mods, IReadOnlyList<string> order)
    {
        // A mod that misses something is itself missing for others.
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var mod in mods.Where(m => m.Wanted))
                if ((mod.Problem = Lacks(mod, mods)) != null) changed = true;
        }
        var open = mods.Where(m => m.Wanted)
            .OrderBy(m => order.ToList().IndexOf(m.Id) is >= 0 and var place ? place : int.MaxValue).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
        var ordered = new List<ModEntry>();
        while (open.Count > 0)
        {
            var next = open.Find(m => !open.Any(other => other != m && m.Manifest.Names(other.Id)));
            if (next == null)
            {
                // Only those in the circle itself, not those that come after it.
                var circle = open.Where(m => Reaches(m, m, open)).ToList();
                foreach (var mod in circle) mod.Problem = new(ModProblemKind.Circle, string.Join(", ", circle.Select(m => m.Id)));
                return Resolve(mods, order);
            }
            open.Remove(next);
            ordered.Add(next);
        }
        return ordered;
    }

    /// <summary>Loads the C# of all; false when that went wrong for one, which has its <see cref="ModEntry.Problem"/> then.</summary>
    private static bool LoadCode(List<ModEntry> ordered, bool server)
    {
        foreach (var mod in ordered)
        {
            mod.Loader = null;
            if ((server ? mod.Manifest.ServerCode : mod.Manifest.Code) is not { } file) continue;
            try { mod.Loader = ModCode.Load(mod.Id, mod.Folder, file, [.. ordered.Where(other => mod.Manifest.Names(other.Id)).Select(other => other.Loader).OfType<ModCode>()]); }
            catch (InvalidDataException e)
            {
                mod.Problem = new(ModProblemKind.Broken, e.Message);
                return false;
            }
        }
        return true;
    }

    // The game itself is a pack that is always there.
    private static ModProblem? WrongGame(ModEntry mod, ModVersion game) =>
        mod.Manifest.After.Where(other => other.Key == ContentFolders.CoreNamespace && !other.Value.Contains(game))
            .Select(other => new ModProblem(ModProblemKind.WrongVersion, other.Key, other.Value.ToString(), game.Text)).FirstOrDefault();

    private static ModProblem? Lacks(ModEntry mod, List<ModEntry> mods)
    {
        foreach (var (id, range) in mod.Manifest.Requires)
        {
            if (id == ContentFolders.CoreNamespace) continue;
            var other = mods.Find(m => m.Id == id && m.Wanted);
            if (other == null) return mods.Exists(m => m.Id == id) ? new(ModProblemKind.NotLoaded, id) : new(ModProblemKind.Missing, id, range.ToString());
        }
        foreach (var (id, range) in mod.Manifest.After)
            if (mods.Find(m => m.Id == id && m.Wanted) is { } other && !range.Contains(other.Manifest.Version))
                return new(ModProblemKind.WrongVersion, id, range.ToString(), other.Manifest.Version.Text);
        return null;
    }

    private static bool Reaches(ModEntry from, ModEntry to, List<ModEntry> among)
    {
        var seen = new HashSet<ModEntry>();
        var open = new Stack<ModEntry>([from]);
        while (open.TryPop(out var mod))
            foreach (var next in among.Where(m => mod.Manifest.Names(m.Id)))
            {
                if (next == to) return true;
                if (seen.Add(next)) open.Push(next);
            }
        return false;
    }

    /// <summary>
    /// The order with <paramref name="id"/> one place earlier (-1) or later (1), or null when it is at the end or one of the
    /// two needs to come after the other.
    /// </summary>
    public IReadOnlyList<string>? Moved(string id, int by)
    {
        var loaded = Mods.Where(m => m.Loaded).ToList();
        int from = loaded.FindIndex(m => m.Id == id), to = from + by;
        if (from < 0 || to < 0 || to >= loaded.Count) return null;
        var (earlier, later) = by < 0 ? (loaded[to], loaded[from]) : (loaded[from], loaded[to]);
        if (later.Manifest.Names(earlier.Id)) return null;
        (loaded[from], loaded[to]) = (loaded[to], loaded[from]);
        return [.. loaded.Select(m => m.Id)];
    }

    /// <summary>A loaded mod; null when there is none with this id.</summary>
    public ModEntry? Find(string id) => Mods.FirstOrDefault(mod => mod.Loaded && mod.Id == id);

    /// <summary>Features that loaded mods switch off.</summary>
    public IEnumerable<string> RemovedFeatures => Mods.Where(m => m.Loaded).SelectMany(m => m.Manifest.WithoutFeatures).Distinct();

    /// <summary>The version of the game, from its own <see cref="ModManifest"/>.</summary>
    public ModVersion GameVersion => Content.Packs.FirstOrDefault(pack => pack.Id == ContentFolders.CoreNamespace)?.Manifest.Version ?? new ModVersion("0");

    /// <summary>
    /// The mods a server and its players must share, one per line with version and the settings that are not the default.
    /// Two sides with the same text have the same ones.
    /// </summary>
    public string SharedMods => string.Join('\n', Mods.Where(m => m is { Loaded: true, Manifest.Side: ModSide.Both })
        .OrderBy(m => m.Id, StringComparer.Ordinal)
        .Select(m => $"{m.Id} {m.Manifest.Version}{(m.Settings.SharedChoices is { Length: > 0 } choices ? $" ({choices})" : "")}"));
}
