using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace EdwinCraft.Core.Content.Mods;

public enum ModSettingType { Bool, Number, Choice, Text }

/// <summary>One setting a mod offers, described well enough to draw an editor for it without knowing the mod.</summary>
/// <param name="Step">Numbers go in such steps from <paramref name="Min"/> (or 0); 0 for any number.</param>
/// <param name="Personal">Every player may choose their own value on a server (looks); otherwise it must be the server's.</param>
public sealed record ModSetting(string Key, ModSettingType Type, string Name, string Description, JsonValue Default,
    double? Min, double? Max, double Step, IReadOnlyList<string> Choices, bool Personal)
{
    /// <summary>The value of a number setting.</summary>
    public static double NumberOf(JsonValue value) => double.Parse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The value if the setting can have it, else null.</summary>
    public JsonValue? Accept(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        switch (Type)
        {
            case ModSettingType.Bool: return value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? value : null;
            case ModSettingType.Text: return value.GetValueKind() == JsonValueKind.String ? value : null;
            case ModSettingType.Choice: return value.GetValueKind() == JsonValueKind.String && Choices.Contains(value.GetValue<string>()) ? value : null;
            default:
                if (value.GetValueKind() != JsonValueKind.Number || !double.TryParse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out double number)
                    || !double.IsFinite(number)) return null;
                double from = Min ?? 0;
                if (Step > 0) number = Math.Round(from + Math.Round((number - from) / Step) * Step, 9);
                if (number < Min || number > Max) return null;
                // Written as a whole number where it is one, for fields that take nothing else.
                return number == Math.Floor(number) && Math.Abs(number) < 1e15 ? JsonValue.Create((long)number) : JsonValue.Create(number);
        }
    }
}

/// <summary>
/// The settings of a mod: what there is comes from <c>settings.json</c> in its folder, what the player chose from a file
/// of their own, so an update of the mod keeps it. The mod's JSON files use a setting by writing
/// <c>{ "setting": "key" }</c> in place of a value.
/// </summary>
public sealed class ModSettings
{
    public const string FileName = "settings.json";
    private readonly Dictionary<string, JsonValue> _chosen = new(StringComparer.Ordinal);

    public IReadOnlyList<ModSetting> All { get; }
    public static ModSettings None { get; } = new([]);

    private ModSettings(IReadOnlyList<ModSetting> all) => All = all;

    private sealed class SettingFile
    {
        public ModSettingType? Type { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public JsonNode? Default { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public double Step { get; set; }
        public List<string>? Choices { get; set; }
        public bool Personal { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <summary>Reads the description; throws <see cref="InvalidDataException"/> saying what is wrong.</summary>
    public static ModSettings Parse(string json)
    {
        Dictionary<string, SettingFile>? files;
        try { files = JsonSerializer.Deserialize<Dictionary<string, SettingFile>>(json, JsonOptions); }
        catch (JsonException e) { throw new InvalidDataException($"{FileName}: {e.Message}", e); }
        return new ModSettings([.. (files ?? []).Select(entry => From(entry.Key, entry.Value))]);
    }

    private static ModSetting From(string key, SettingFile? file)
    {
        InvalidDataException Bad(string why) => new($"{FileName}: setting '{key}' {why}");
        if (file?.Type is not { } type) throw Bad("needs a \"type\": bool, number, choice or text");
        if (type == ModSettingType.Choice && file.Choices is not { Count: > 0 }) throw Bad("needs \"choices\"");
        if (file.Min > file.Max || !(file.Step >= 0)) throw Bad("has limits that leave no value");
        var setting = new ModSetting(key, type, string.IsNullOrWhiteSpace(file.Name) ? key : file.Name.Trim(), file.Description?.Trim() ?? "",
            JsonValue.Create(false), file.Min, file.Max, file.Step, file.Choices ?? [], file.Personal);
        return setting with { Default = setting.Accept(file.Default) ?? throw Bad("needs a \"default\" that fits its type and limits") };
    }

    public ModSetting? Find(string key) => All.FirstOrDefault(s => s.Key == key);

    /// <summary>The player's value, or the default. Throws <see cref="InvalidDataException"/> for a setting there is not.</summary>
    public JsonValue Get(string key) => _chosen.TryGetValue(key, out var value) ? value
        : Find(key)?.Default ?? throw new InvalidDataException($"there is no setting '{key}' in {FileName}");

    // For the mod's own code.
    public bool Bool(string key) => Get(key).GetValue<bool>();
    public double Number(string key) => ModSetting.NumberOf(Get(key));
    /// <summary>The value of a text or a choice.</summary>
    public string Text(string key) => Get(key).GetValue<string>();

    /// <summary>Whether the player chose something else than the default.</summary>
    public bool IsChosen(string key) => _chosen.ContainsKey(key);

    /// <summary>Chooses a value; null goes back to the default. False (and nothing changes) when the setting cannot have it.</summary>
    public bool Set(string key, JsonNode? value)
    {
        if (Find(key) is not { } setting) return false;
        if (value == null) { _chosen.Remove(key); return true; }
        if (setting.Accept(value) is not { } accepted) return false;
        if (JsonNode.DeepEquals(accepted, setting.Default)) _chosen.Remove(key);
        else _chosen[key] = accepted;
        return true;
    }

    /// <summary>Takes over the saved choices; what no longer fits (after an update) goes back to the default.</summary>
    public void LoadChoices(string path)
    {
        try
        {
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject saved) return;
            foreach (var (key, value) in saved) if (value != null) Set(key, value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Console.Error.WriteLine($"[Mods] Could not read {path}, using the defaults: {e.Message}");
        }
    }

    /// <summary>Writes the values that are not the default. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</summary>
    public void SaveChoices(string path)
    {
        if (_chosen.Count == 0 && !File.Exists(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", new JsonObject(_chosen.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value.DeepClone()))).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>The choices everyone on a server has to share, for comparing two sides; empty when all are the defaults.</summary>
    public string SharedChoices => string.Join(",", _chosen.Where(c => Find(c.Key) is { Personal: false }).OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key}={c.Value.ToJsonString()}"));

    /// <summary>Puts the values in place of every <c>{ "setting": "key" }</c> inside <paramref name="node"/>.</summary>
    internal JsonNode? Fill(JsonNode? node)
    {
        if (node is JsonObject { Count: 1 } use && use["setting"] is JsonValue key && key.GetValueKind() == JsonValueKind.String)
            return Get(key.GetValue<string>()).DeepClone();
        if (node is JsonObject obj)
            foreach (string name in obj.Select(p => p.Key).ToList())
            {
                var filled = Fill(obj[name]);
                if (!ReferenceEquals(filled, obj[name])) obj[name] = filled;
            }
        else if (node is JsonArray array)
            for (int i = 0; i < array.Count; i++)
            {
                var filled = Fill(array[i]);
                if (!ReferenceEquals(filled, array[i])) array[i] = filled;
            }
        return node;
    }
}
