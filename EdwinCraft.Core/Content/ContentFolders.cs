using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content.Mods;

namespace EdwinCraft.Core.Content;

/// <summary>
/// The one content tree: the game's own <c>Content/Core/&lt;kind&gt;/</c> and that of every mod, with the kinds Blocks,
/// Textures, Models, Sounds, Music, Characters, Recipes, Structures, Societies, Text and so on. Core is read first, then the mods in their
/// loading order (<see cref="ModSet"/>). Everything is loose files on disk, so the headless server reads the same content
/// as the game. Loaders ask here for files instead of looking into folders, since mods can change files of others.
/// Static because the files on disk and the code of loaded mods are one for the whole process.
/// </summary>
public static class ContentFolders
{
    public const string CoreNamespace = "core";
    public static readonly string[] Kinds = ["Blocks", "Textures", "Materials", "Models", "Sounds", "Music", "Characters", "Recipes", "Goals", "Structures", "Societies", "Text", "Ui"];

    /// <summary>The content root found next to the game (see <see cref="BlockRegistry.ResolveContentRoot"/>).</summary>
    public static string Root => BlockRegistry.ResolveContentRoot();

    private static readonly object Gate = new();
    private static (string Root, ModSet Set)? _mods;
    // While mods are tried out, the content being tried.
    [ThreadStatic] private static ContentSet? _trying;

    /// <summary>The mods in use; without <see cref="UseMods"/> only what lies beside Core.</summary>
    public static ModSet Mods
    {
        get
        {
            string root = Path.GetFullPath(Root);
            lock (Gate)
            {
                if (_mods is { } mods && mods.Root == root) return mods.Set;
                var set = ModSet.Load(root, new ModOptions());
                _mods = (root, set);
                return set;
            }
        }
    }

    /// <summary>
    /// Finds, orders and tries out the mods and uses those that work from now on. Only while no world is open. Logs what
    /// is not loaded and why.
    /// </summary>
    public static ModSet UseMods(ModOptions options)
    {
        string root = Path.GetFullPath(Root);
        var set = ModSet.Load(root, options, content => Using(content, () => ContentCheck.Run(content)));
        lock (Gate) _mods = (root, set);
        Outdated = false;
        foreach (var mod in set.Mods)
        {
            if (mod.Loaded) Console.WriteLine($"[Mods] Loaded {mod.Id} {mod.Manifest.Version}");
            else if (mod.Problem is { } problem) Console.Error.WriteLine($"[Mods] Left out {mod.Id}: {problem}");
            foreach (string warning in mod.Warnings) Console.Error.WriteLine($"[Mods] {mod.Id}: {warning}");
        }
        foreach (var conflict in set.Content.Conflicts) Console.Error.WriteLine($"[Mods] {conflict.Winner} and {conflict.Loser} both change {conflict.What}; {conflict.Winner} wins");
        return set;
    }

    /// <summary>Set when something about the mods was changed while a world was open; the start menu then calls <see cref="UseMods"/>.</summary>
    public static bool Outdated { get; set; }

    /// <summary>Runs <paramref name="action"/> as if this were the content in use, on this thread only.</summary>
    internal static void Using(ContentSet content, Action action)
    {
        var before = _trying;
        _trying = content;
        try { action(); }
        finally { _trying = before; }
    }

    /// <summary>The content in use, or that of another folder, without extra mods.</summary>
    public static ContentSet Of(string? root = null)
    {
        if (root != null && Path.GetFullPath(root) != Path.GetFullPath(Root)) return ModSet.Load(root, new ModOptions()).Content;
        return _trying ?? Mods.Content;
    }

    /// <summary>All JSON files of a kind, in loading order.</summary>
    public static IEnumerable<ContentFile> Files(string kind, string? root = null) => Of(root).Files(kind);

    /// <summary>Namespace folders, "core" first, then in loading order.</summary>
    public static IReadOnlyList<string> Namespaces(string? root = null) => [.. Of(root).Packs.Select(pack => pack.Folder)];

    /// <summary>The <paramref name="kind"/> folders that exist, in namespace order. For kinds nobody changes from outside, like texts.</summary>
    public static IEnumerable<string> Folders(string kind, string? root = null) =>
        Namespaces(root).Select(ns => Path.Combine(ns, kind)).Where(Directory.Exists);

    /// <summary>
    /// The file named <paramref name="fileName"/> of a <paramref name="kind"/>; when several namespaces have it,
    /// the last one wins (a mod overrides core). Null when none has it.
    /// </summary>
    public static string? Find(string kind, string fileName, string? root = null) => Of(root).Named(kind, fileName).FirstOrDefault()?.Path;

    /// <summary>One line per namespace with how many files of each kind it has, for the startup log.</summary>
    public static string Describe(string? root = null)
    {
        var namespaces = Namespaces(root);
        if (namespaces.Count == 0) return $"no content found under {Path.GetFullPath(root ?? Root)}";
        return string.Join("; ", namespaces.Select(ns => Path.GetFileName(ns) + ": " + string.Join(", ",
            Kinds.Select(kind => (kind, folder: Path.Combine(ns, kind)))
                .Where(k => Directory.Exists(k.folder))
                .Select(k => $"{Directory.EnumerateFiles(k.folder, "*", SearchOption.AllDirectories).Count()} {k.kind.ToLowerInvariant()}"))));
    }
}
