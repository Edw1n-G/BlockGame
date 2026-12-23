using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Content;

/// <summary>
/// The one content tree: <c>Content/&lt;namespace&gt;/&lt;kind&gt;/</c> with the kinds Blocks, Textures, Sounds, Music,
/// Characters, Recipes, Structures and Text. Namespaces are read "core" first, then the others by name, so a mod is a folder with a new
/// namespace: it adds files, and a file with the same name as an earlier one replaces it. Everything is loose files
/// on disk (nothing embedded), so the headless server reads the same content as the game.
/// </summary>
public static class ContentFolders
{
    public const string CoreNamespace = "core";
    public static readonly string[] Kinds = ["Blocks", "Textures", "Sounds", "Music", "Characters", "Recipes", "Goals", "Structures", "Text"];

    /// <summary>The content root found next to the game (see <see cref="BlockRegistry.ResolveContentRoot"/>).</summary>
    public static string Root => BlockRegistry.ResolveContentRoot();

    /// <summary>Namespace folders, "core" first, then by name.</summary>
    public static IReadOnlyList<string> Namespaces(string? root = null)
    {
        root ??= Root;
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root)
            .OrderBy(d => string.Equals(Path.GetFileName(d), CoreNamespace, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(d => Path.GetFileName(d), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The <paramref name="kind"/> folders that exist, in namespace order.</summary>
    public static IEnumerable<string> Folders(string kind, string? root = null) =>
        Namespaces(root).Select(ns => Path.Combine(ns, kind)).Where(Directory.Exists);

    /// <summary>
    /// The file named <paramref name="fileName"/> in a <paramref name="kind"/> folder; when several namespaces have it,
    /// the last one wins (a mod overrides core). Null when none has it.
    /// </summary>
    public static string? Find(string kind, string fileName, string? root = null) =>
        Folders(kind, root).Select(folder => Path.Combine(folder, fileName)).LastOrDefault(File.Exists);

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
