using System.Globalization;
using System.Text;

namespace EdwinCraft.Networking;

/// <summary>Which player names a server accepts, and which of them count as the same.</summary>
public static class PlayerNames
{
    /// <summary>The name as it is used, or null when it is empty or has characters that show nothing (they would hide a copied name).</summary>
    public static string? Clean(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.Length == 0) return null;
        foreach (var rune in trimmed.EnumerateRunes())
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse)
                return null;
        return trimmed;
    }

    /// <summary>Whether two names are the same player's: upper and lower case and different ways to write a letter do not matter.</summary>
    public static bool Same(string a, string b) => Key(a) == Key(b);

    private static string Key(string name) => name.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
}
