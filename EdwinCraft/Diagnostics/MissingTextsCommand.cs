using System.Text.Encodings.Web;
using System.Text.Json;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Diagnostics;

/// <summary>
/// <c>--missing-texts &lt;language&gt;</c> prints what a language still lacks as JSON to translate, each key with the
/// text shown instead. For a new language that is everything.
/// </summary>
public static class MissingTextsCommand
{
    private const string Option = "--missing-texts", BlockPrefix = "block.";

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static bool Handle(string[] args)
    {
        int at = Array.IndexOf(args, Option);
        if (at < 0) return false;
        if (at + 1 >= args.Length) throw new ArgumentException($"{Option} needs a language, such as {Option} fr");
        Console.WriteLine(JsonSerializer.Serialize(Missing(args[at + 1]), Readable));
        return true;
    }

    internal static SortedDictionary<string, string> Missing(string language)
    {
        var missing = UiText.Missing(language);
        // The game shows the English names from the block files for these, not the names of another language.
        using var session = new EngineSession(new GameSettings());
        string before = UiText.Language;
        UiText.Load(UiText.CommonLanguage);
        foreach (string key in missing.Keys.Where(key => key.StartsWith(BlockPrefix, StringComparison.Ordinal)).ToList())
            if (session.BlockRegistry.TryGetBlockId(key[BlockPrefix.Length..], out ushort block)) missing[key] = session.BlockRegistry.GetDisplayName(block);
        UiText.Load(before);
        return missing;
    }
}
