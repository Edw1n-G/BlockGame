using System.Globalization;
using System.Text.Json;

namespace EdwinCraft.Core.Content;

/// <summary>
/// The one string table for text a player reads: <c>Content/&lt;namespace&gt;/Text/&lt;language&gt;.json</c>, a flat
/// object of key to text ("pause.resume": "Weiter"). More files of a language can lie in <c>Text/&lt;language&gt;/</c>,
/// such as the names of all blocks. Namespaces are merged in content order, so a mod can add a
/// language or replace single texts. Keys missing from the chosen language fall back to the default language, then to
/// the key itself (so a missing text shows up in the game instead of crashing). Log lines and exception messages stay
/// in English in the code; they are for developers, not players.
/// </summary>
public static class UiText
{
    public const string DefaultLanguage = "de";
    public const string Kind = "Text";

    /// <summary>The key of a language's name for itself; a language without it is not offered to players.</summary>
    private const string NameKey = "language.name";

    private static Dictionary<string, string>? _texts, _own;
    private static readonly HashSet<string> _reportedMissing = [];

    /// <summary>The language currently loaded.</summary>
    public static string Language { get; private set; } = DefaultLanguage;

    /// <summary>Loads <paramref name="language"/> (over the default language) from every namespace.</summary>
    public static void Load(string? language = null, string? root = null)
    {
        language = string.IsNullOrWhiteSpace(language) ? DefaultLanguage : language;
        var texts = ReadTable(language, root);
        var own = Read(language, root);
        lock (_reportedMissing)
        {
            (_texts, _own) = (texts, own);
            _reportedMissing.Clear();
            Language = language;
        }
    }

    /// <summary>The texts of <paramref name="language"/> over those of the default language, without loading them.</summary>
    public static Dictionary<string, string> ReadTable(string language, string? root = null)
    {
        var texts = Read(DefaultLanguage, root);
        if (language == DefaultLanguage) return texts;
        var chosen = Read(language, root);
        if (chosen.Count == 0) Console.Error.WriteLine($"[Text] No texts for language '{language}', using '{DefaultLanguage}'.");
        foreach (var (key, text) in chosen) texts[key] = text;
        return texts;
    }

    /// <summary>The languages players can choose: the name of the file and what the language calls itself.</summary>
    public static IReadOnlyList<(string Language, string Name)> Languages(string? root = null)
    {
        var files = ContentFolders.Folders(Kind, root).SelectMany(folder => Directory.EnumerateFiles(folder, "*.json"));
        var languages = new List<(string, string)>();
        foreach (string language in files.Select(file => Path.GetFileNameWithoutExtension(file)).Distinct().Order(StringComparer.Ordinal))
            if (Read(language, root).TryGetValue(NameKey, out var name)) languages.Add((language, name));
        return languages;
    }

    /// <summary>
    /// The text the chosen language itself has for <paramref name="key"/>, or null. For texts with a better replacement
    /// than another language's, such as the name in a block's file.
    /// </summary>
    public static string? Own(string key)
    {
        if (_own == null) Load(Language);
        return _own!.GetValueOrDefault(key);
    }

    /// <summary>All keys and texts of the loaded language.</summary>
    public static IReadOnlyDictionary<string, string> All => Texts;

    /// <summary>The text for <paramref name="key"/>; the key itself when no file has it.</summary>
    public static string T(string key)
    {
        if (Texts.TryGetValue(key, out var text)) return text;
        lock (_reportedMissing)
        {
            if (_reportedMissing.Add(key)) Console.Error.WriteLine($"[Text] Missing text '{key}' for language '{Language}'.");
        }
        return key;
    }

    /// <summary>The text for <paramref name="key"/> with {0}, {1}... filled in.</summary>
    public static string T(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(key), args);

    private static Dictionary<string, string> Texts
    {
        get
        {
            if (_texts == null) Load(Language);
            return _texts!;
        }
    }

    private static Dictionary<string, string> Read(string language, string? root)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in ContentFolders.Folders(Kind, root))
        {
            string main = Path.Combine(folder, language + ".json"), more = Path.Combine(folder, language);
            if (File.Exists(main)) ReadFile(main, texts);
            if (!Directory.Exists(more)) continue;
            foreach (string path in Directory.EnumerateFiles(more, "*.json").Order(StringComparer.Ordinal)) ReadFile(path, texts);
        }
        return texts;
    }

    private static void ReadFile(string path, Dictionary<string, string> texts)
    {
        try
        {
            foreach (var (key, text) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? []) texts[key] = text;
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Text file {path} is not a JSON object of key to text: {e.Message}", e);
        }
    }
}
