using System.Globalization;

namespace EdwinCraft.Core.Content;

/// <summary>
/// Fills numbers and names into a text the way its language writes them. Besides the usual formats a text can have
/// <c>{0:plural:Ziel|Ziele}</c>: the form of a word that fits the number, see <see cref="PluralRule"/>.
/// </summary>
internal sealed class TextFormat(CultureInfo culture, PluralRule plural) : IFormatProvider, ICustomFormatter
{
    private const string Plural = "plural:";

    public CultureInfo Culture => culture;

    public object? GetFormat(Type? type) => type == typeof(ICustomFormatter) ? this : culture.GetFormat(type);

    public string Format(string? format, object? value, IFormatProvider? provider)
    {
        if (format?.StartsWith(Plural, StringComparison.Ordinal) == true)
            return plural.Choose(Convert.ToInt64(value, CultureInfo.InvariantCulture), format[Plural.Length..].Split('|'));
        return value is IFormattable formattable ? formattable.ToString(format, culture) : value?.ToString() ?? "";
    }
}
