using System.Globalization;
using System.Text.Json;

namespace EdwinCraft.Core.Content;

/// <summary>
/// The one string table for text a player reads: <c>Content/&lt;namespace&gt;/Text/&lt;language&gt;.json</c>, a flat
/// object of key to text ("pause.resume": "Weiter"). More files of a language can lie in <c>Text/&lt;language&gt;/</c>,
/// such as the names of all blocks, and fonts for its letters. Namespaces are merged in content order, so a mod can add
/// a language or replace single texts. No code knows which languages there are: a language is its files, and the
/// <c>language.*</c> keys in them say what it needs. A missing text comes from the languages it falls back to, then it
/// is the key itself (so it shows up in the game instead of crashing). Log lines and exception messages stay in English
/// in the code; they are for developers, not players. Static because a program speaks one language at a time and every
/// line of the UI asks for its text.
/// </summary>
public static class UiText
{
    /// <summary>The language texts are written in first; it has every key.</summary>
    public const string DefaultLanguage = "de";
    /// <summary>What a language falls back to before <see cref="DefaultLanguage"/>, because more players can read it.</summary>
    public const string CommonLanguage = "en";
    public const string Kind = "Text";

    /// <summary>The language's name for itself; a language without it is not offered to players.</summary>
    private const string NameKey = "language.name";
    /// <summary>The language to take missing texts from first ("pt" for "pt-BR" needs no such line).</summary>
    private const string FallbackKey = "language.fallback";
    /// <summary>The formula of the <see cref="PluralRule"/>.</summary>
    private const string PluralKey = "language.plural";

    private static Dictionary<string, string>? _texts, _own;
    private static TextFormat _format = new(CultureInfo.CurrentCulture, PluralRule.Parse(PluralRule.Default));
    private static readonly HashSet<string> _reportedMissing = [];

    /// <summary>The language currently loaded.</summary>
    public static string Language { get; private set; } = DefaultLanguage;

    /// <summary>How the loaded language writes numbers and dates.</summary>
    public static CultureInfo Culture => _format.Culture;

    /// <summary>Loads <paramref name="language"/> over the ones it falls back to, from every namespace.</summary>
    public static void Load(string? language = null, string? root = null)
    {
        language = string.IsNullOrWhiteSpace(language) ? DefaultLanguage : language;
        var texts = ReadTable(language, root);
        var own = Merge(Relatives(language, root), root);
        var format = new TextFormat(CultureOf(language), PluralOf(language, own));
        lock (_reportedMissing)
        {
            (_texts, _own, _format) = (texts, own, format);
            _reportedMissing.Clear();
            Language = language;
        }
    }

    /// <summary>The texts of <paramref name="language"/> over those it falls back to, without loading them.</summary>
    public static Dictionary<string, string> ReadTable(string language, string? root = null)
    {
        var chain = Relatives(language, root);
        if (language != DefaultLanguage) chain = [.. chain.Append(CommonLanguage).Append(DefaultLanguage).Distinct()];
        if (Read(language, root).Count == 0) Console.Error.WriteLine($"[Text] No texts for language '{language}', using '{chain.Find(other => Read(other, root).Count > 0)}'.");
        return Merge(chain, root);
    }

    /// <summary>The languages players can choose, by name: the name of the file and what the language calls itself.</summary>
    public static IReadOnlyList<(string Language, string Name)> Languages(string? root = null)
    {
        var files = ContentFolders.Folders(Kind, root).SelectMany(folder => Directory.EnumerateFiles(folder, "*.json"));
        var names = new Dictionary<string, string>();
        foreach (string file in files)
        {
            var texts = new Dictionary<string, string>();
            ReadFile(file, texts);
            if (texts.TryGetValue(NameKey, out string? name)) names[Path.GetFileNameWithoutExtension(file)] = name;
        }
        return [.. names.OrderBy(l => l.Value, StringComparer.InvariantCultureIgnoreCase).Select(l => (l.Key, l.Value))];
    }

    /// <summary>
    /// The language to start with when the player has not chosen one: the system's if there are texts for it ("fr" for a
    /// Canadian "fr-CA"), else <see cref="CommonLanguage"/>; <see cref="DefaultLanguage"/> on a system without a language.
    /// </summary>
    public static string ForSystem(CultureInfo system, string? root = null)
    {
        if (system.Name.Length == 0) return DefaultLanguage;
        var known = Languages(root).Select(l => l.Language).ToList();
        for (var culture = system; culture.Name.Length > 0; culture = culture.Parent)
            if (known.Find(l => l.Equals(culture.Name, StringComparison.OrdinalIgnoreCase)) is { } language) return language;
        return CommonLanguage;
    }

    /// <summary>The font files (ttf, otf) of a language, which lie beside its other texts in <c>Text/&lt;language&gt;/</c>.</summary>
    public static IReadOnlyList<string> Fonts(string language, string? root = null) =>
    [
        .. ContentFolders.Folders(Kind, root).Select(folder => Path.Combine(folder, language)).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder).Where(file => Path.GetExtension(file).ToLowerInvariant() is ".ttf" or ".otf")
                .Order(StringComparer.Ordinal))
    ];

    /// <summary>What <paramref name="language"/> has no text for yet, with the text shown instead.</summary>
    public static SortedDictionary<string, string> Missing(string language, string? root = null)
    {
        var own = Merge(Relatives(language, root), root);
        return new(ReadTable(language, root).Where(text => !own.ContainsKey(text.Key)).ToDictionary(), StringComparer.Ordinal);
    }

    // The language itself and those it names or belongs to, nearest first: "pt-BR", "pt".
    private static List<string> Relatives(string language, string? root)
    {
        var chain = new List<string>();
        for (string? next = language; next != null && !chain.Contains(next);)
        {
            chain.Add(next);
            next = Read(next, root).GetValueOrDefault(FallbackKey) ?? (next.LastIndexOf('-') is > 0 and var dash ? next[..dash] : null);
        }
        return chain;
    }

    private static Dictionary<string, string> Merge(IEnumerable<string> nearestFirst, string? root)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string language in nearestFirst.Reverse())
            foreach (var (key, text) in Read(language, root)) texts[key] = text;
        return texts;
    }

    private static CultureInfo CultureOf(string language)
    {
        try { return CultureInfo.GetCultureInfo(language); }
        catch (CultureNotFoundException) { return CultureInfo.CurrentCulture; }
    }

    private static PluralRule PluralOf(string language, Dictionary<string, string> own)
    {
        try { return PluralRule.Parse(own.GetValueOrDefault(PluralKey) ?? PluralRule.Default); }
        catch (FormatException e)
        {
            Console.Error.WriteLine($"[Text] Language '{language}': {e.Message}");
            return PluralRule.Parse(PluralRule.Default);
        }
    }

    /// <summary>
    /// The text the chosen language itself (or a relative, as "pt" for "pt-BR") has for <paramref name="key"/>, or null.
    /// For texts with a better replacement than another language's, such as the name in a block's file.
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

    /// <summary>The text for <paramref name="key"/> with {0}, {1}... filled in (<see cref="TextFormat"/>).</summary>
    public static string T(string key, params object?[] args)
    {
        string text = T(key);
        try { return string.Format(_format, text, args); }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
        {
            // A slip in a translation must not end the game.
            lock (_reportedMissing)
            {
                if (_reportedMissing.Add(key)) Console.Error.WriteLine($"[Text] '{key}' of language '{Language}' cannot be filled in: {e.Message}");
            }
            return text;
        }
    }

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
            Console.Error.WriteLine($"[Text] Skipped {path}, which is not a JSON object of key to text: {e.Message}");
        }
    }
}
