using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdwinCraft.Core.Content.Mods;

namespace EdwinCraft.Core.Content;

/// <summary>
/// What the UI looks like: <c>Content/Core/Ui/theme.json</c> with colors, fonts, sizes and places, beside the pictures
/// it is drawn with. A mod changes single values with <c>Changes/core/Ui/theme.json</c> and replaces a picture or a font
/// with a file of the same name there. Plain data, so that mistakes are found without a window.
/// </summary>
public sealed record UiLook
{
    public const string Kind = "Ui", FileName = "theme.json", FontFolder = "Fonts";

    /// <summary>Every picture the UI draws with; a look has all of them.</summary>
    public static readonly string[] Pictures =
        ["surface", "frame", "slot", "slot_selected", "highlight", "grain", "vignette", "title"];

    public required UiColors Colors { get; init; }
    public required UiFonts Fonts { get; init; }
    public required UiSizes Sizes { get; init; }
    /// <summary>How many points a pixel of the pictures is wide.</summary>
    public required float Pixel { get; init; }
    /// <summary>The part of the frame picture, in its pixels, that belongs to a corner and is not stretched.</summary>
    public required int FrameCorner { get; init; }
    /// <summary>How strong the film grain over the menus is, 0 to 1.</summary>
    public required float Grain { get; init; }
    /// <summary>How dark the corners of the screen are behind menus, 0 to 1.</summary>
    public required float Vignette { get; init; }
    public required UiPlaces Places { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new UiColor.Converter(), new JsonStringEnumConverter<UiAnchor>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    /// <summary>The look of <paramref name="content"/>. Throws <see cref="InvalidDataException"/> when something about it is wrong.</summary>
    public static UiLook Load(ContentSet content)
    {
        var file = content.Named(Kind, FileName).FirstOrDefault() ?? throw new InvalidDataException($"{Kind}/{FileName} is missing");
        var look = file.Read(Parse);
        foreach (string picture in Pictures) _ = PictureOf(content, picture);
        foreach (string font in look.Fonts.All) _ = FontOf(content, font);
        return look;
    }

    public static UiLook Parse(string json)
    {
        var look = JsonSerializer.Deserialize<UiLook>(json, Options) ?? throw new InvalidDataException("is empty");
        if (look.Pixel is not (>= 0.5f and <= 8)) throw new InvalidDataException("pixel must be from 0.5 to 8");
        if (look.FrameCorner is not (>= 1 and <= 64)) throw new InvalidDataException("frame_corner must be from 1 to 64");
        if (look.Grain is not (>= 0 and <= 1) || look.Vignette is not (>= 0 and <= 1)) throw new InvalidDataException("grain and vignette must be from 0 to 1");
        foreach (float size in new[] { look.Sizes.Body, look.Sizes.Entry, look.Sizes.Heading, look.Sizes.Title })
            if (size is not (>= 6 and <= 200)) throw new InvalidDataException("sizes must be from 6 to 200");
        return look;
    }

    /// <summary>The file of one of the <see cref="Pictures"/>.</summary>
    public static string PictureOf(ContentSet content, string name) => PathOf(content, $"{name}.png");

    /// <summary>The file of a font that <see cref="Fonts"/> names.</summary>
    public static string FontOf(ContentSet content, string name) => PathOf(content, $"{FontFolder}/{name}");

    private static string PathOf(ContentSet content, string relative) =>
        content.Named(Kind, relative).FirstOrDefault()?.Path ?? throw new InvalidDataException($"{Kind}/{relative} is missing");
}

public sealed record UiColors
{
    public required UiColor Text { get; init; }
    public required UiColor WeakText { get; init; }
    public required UiColor Heading { get; init; }
    /// <summary>The name of the game, and what is said to someone who died.</summary>
    public required UiColor Title { get; init; }
    /// <summary>What matters most right now: the next goal, the chosen place.</summary>
    public required UiColor Accent { get; init; }
    public required UiColor Good { get; init; }
    public required UiColor Bad { get; init; }
    public required UiColor Info { get; init; }
    public required UiColor Border { get; init; }
    /// <summary>A part of a page that is set apart from the rest.</summary>
    public required UiColor Panel { get; init; }
    /// <summary>Behind text and pictures that lie directly on the world.</summary>
    public required UiColor Shade { get; init; }
    /// <summary>Behind what the player types.</summary>
    public required UiColor Field { get; init; }
    public required UiColor Button { get; init; }
    public required UiColor ButtonHovered { get; init; }
    public required UiColor ButtonPressed { get; init; }
    /// <summary>The chosen one of a group, and marked text.</summary>
    public required UiColor Chosen { get; init; }
    /// <summary>A key on the picture of the keyboard.</summary>
    public required UiColor Key { get; init; }
}

/// <summary>Font files in <c>Ui/Fonts</c>. Letters a font lacks come from the built-in fonts and those of the languages.</summary>
public sealed record UiFonts
{
    public required string Body { get; init; }
    public required string Heading { get; init; }
    public required string Title { get; init; }

    [JsonIgnore] public IEnumerable<string> All => [Body, Heading, Title];
}

/// <summary>Heights of text in points.</summary>
public sealed record UiSizes
{
    public required float Body { get; init; }
    /// <summary>The lines of the start and the pause menu, and messages in the middle of the screen.</summary>
    public required float Entry { get; init; }
    public required float Heading { get; init; }
    public required float Title { get; init; }
}

public enum UiAnchor { TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight }

/// <summary>Where something is: which point of the screen it sticks to, and how many points it is moved from there.</summary>
public sealed record UiPlace(UiAnchor Anchor, float X, float Y);

public sealed record UiPlaces
{
    /// <summary>The bar; hearts, food and tools go with it.</summary>
    public required UiPlace Hotbar { get; init; }
    public required UiPlace Compass { get; init; }
    /// <summary>Name and health of a giant.</summary>
    public required UiPlace Giant { get; init; }
    public required UiPlace Chat { get; init; }
    /// <summary>What slows the game down and what helps.</summary>
    public required UiPlace Performance { get; init; }
    public required UiPlace Players { get; init; }
    public required UiPlace StartMenu { get; init; }
    public required UiPlace StartPicture { get; init; }
    public required UiPlace PauseMenu { get; init; }
    /// <summary>Inventory, crafting, chest, furnace and conversations.</summary>
    public required UiPlace Menus { get; init; }
}

/// <summary>A color with its opacity, written "#rrggbb" or "#rrggbbaa".</summary>
public readonly record struct UiColor(byte R, byte G, byte B, byte A = 255)
{
    public static UiColor Parse(string? text)
    {
        if (text is not { Length: 7 or 9 } || text[0] != '#' || !uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value))
            throw new InvalidDataException($"'{text}' is no color like \"#a02018\" or \"#a02018c0\"");
        if (text.Length == 7) value = value << 8 | 0xFF;
        return new((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    internal sealed class Converter : JsonConverter<UiColor>
    {
        public override UiColor Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            Parse(reader.TokenType == JsonTokenType.String ? reader.GetString() : null);

        public override void Write(Utf8JsonWriter writer, UiColor value, JsonSerializerOptions options) =>
            writer.WriteStringValue($"#{value.R:x2}{value.G:x2}{value.B:x2}{value.A:x2}");
    }
}
