using EdwinCraft.Core.Content;
using Egui;
using Egui.Epaint.Text;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// Fonts a language brings along (<see cref="UiText.Fonts"/>) for letters the built-in ones lack, which have Latin,
/// Greek and Cyrillic. They only step in for such letters.
/// </summary>
internal static class LanguageFonts
{
    public static void Add(Context ctx, string language)
    {
        foreach (string file in UiText.Fonts(language)) Add(ctx, language, file);
    }

    /// <summary>The fonts of every language, the current one's first: Chinese and Japanese share letters they draw differently.</summary>
    public static void AddAll(Context ctx)
    {
        Add(ctx, UiText.Language);
        foreach (var (language, _) in UiText.Languages())
            if (language != UiText.Language) Add(ctx, language);
    }

    private static void Add(Context ctx, string language, string file)
    {
        try
        {
            ctx.AddFont(new FontInsert($"{language}/{Path.GetFileName(file)}", FontData.FromOwned([.. File.ReadAllBytes(file)]),
            [
                default(InsertFontFamily) with { Family = new FontFamily.Proportional(), Priority = FontPriority.Lowest },
                default(InsertFontFamily) with { Family = new FontFamily.Monospace(), Priority = FontPriority.Lowest },
            ]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Text] Font {file} cannot be read: {e.Message}");
        }
    }
}
