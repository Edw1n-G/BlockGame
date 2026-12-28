using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdwinCraft.Core.Content.Mods;

/// <summary>A version such as "1.4.2": numbers separated by dots, compared one after the other. Missing ones count as 0.</summary>
public readonly record struct ModVersion(string Text) : IComparable<ModVersion>
{
    public static bool TryParse(string? text, out ModVersion version)
    {
        version = new ModVersion((text ?? "").Trim());
        return version.Text.Length > 0 && version.Text.Split('.').All(part => part.Length is > 0 and < 10 && part.All(char.IsAsciiDigit));
    }

    private int[] Numbers => (Text ?? "").Split('.').Select(part => int.TryParse(part, out int number) ? number : 0).ToArray();

    public int CompareTo(ModVersion other) => Compare(Numbers, other.Numbers, Math.Max(Numbers.Length, other.Numbers.Length));

    /// <summary>Compares only as many numbers as <paramref name="limit"/> has, so 1.9.5 is not above "1.9".</summary>
    internal bool IsAbove(ModVersion limit) => Compare(Numbers, limit.Numbers, limit.Numbers.Length) > 0;

    private static int Compare(int[] a, int[] b, int count)
    {
        for (int i = 0; i < count; i++)
            if (a.ElementAtOrDefault(i).CompareTo(b.ElementAtOrDefault(i)) is var order and not 0) return order;
        return 0;
    }

    public override string ToString() => Text;
}

/// <summary>
/// Which versions of another mod a mod works with; both ends are included and either may be missing. In mod.json
/// <c>{ "min": "1.2", "max": "1.9" }</c>, or just <c>"1.2"</c> for a lowest version. "max": "1.9" lets 1.9.5 through, too.
/// </summary>
[JsonConverter(typeof(Converter))]
public sealed record VersionRange(ModVersion? Min, ModVersion? Max)
{
    public bool Contains(ModVersion version) => !(Min is { } min && version.CompareTo(min) < 0) && !(Max is { } max && version.IsAbove(max));

    /// <summary>"1.2 – 1.9", "≥ 1.2", "≤ 1.9", or empty when every version will do.</summary>
    public override string ToString() => (Min, Max) switch
    {
        ({ } min, { } max) => $"{min} – {max}",
        ({ } min, null) => $"≥ {min}",
        (null, { } max) => $"≤ {max}",
        _ => ""
    };

    private sealed class Converter : JsonConverter<VersionRange>
    {
        public override VersionRange Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return new VersionRange(Version(reader.GetString()), null);
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("a version range is a text or { \"min\", \"max\" }");
            ModVersion? min = null, max = null;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string? key = reader.GetString()?.ToLowerInvariant();
                reader.Read();
                if (reader.TokenType != JsonTokenType.String) throw new JsonException("versions are written as text, like \"1.2\"");
                if (key == "min") min = Version(reader.GetString());
                else if (key == "max") max = Version(reader.GetString());
                else throw new JsonException($"a version range has \"min\" and \"max\", not \"{key}\"");
            }
            if (min is { } low && max is { } high && low.IsAbove(high)) throw new JsonException($"the version range {low} to {high} is empty");
            return new VersionRange(min, max);
        }

        private static ModVersion? Version(string? text) => string.IsNullOrWhiteSpace(text) || text.Trim() == "*" ? null
            : ModVersion.TryParse(text, out var version) ? version : throw new JsonException($"'{text}' is no version like 1.2.0");

        public override void Write(Utf8JsonWriter writer, VersionRange value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            if (value.Min is { } min) writer.WriteString("min", min.Text);
            if (value.Max is { } max) writer.WriteString("max", max.Text);
            writer.WriteEndObject();
        }
    }
}
