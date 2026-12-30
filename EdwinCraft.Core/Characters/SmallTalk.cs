using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// What people say when the player talks to them: keys of the text table, numbered from 0, so new lines need only a new
/// text. <c>npc.&lt;kind&gt;.0</c>, ... are a kind's own; those who live in houses also know <c>npc.any.night.0</c> and
/// <c>npc.any.rain.0</c>, and on a planet tell where the next rain comes from (<c>npc.any.forecast.west.0</c>), and whoever was hit says <c>npc.any.hurt.0</c>. Errands have <c>npc.&lt;kind&gt;.errand.0</c>, ..., one each.
/// </summary>
public static class SmallTalk
{
    /// <summary>Key of the name of a kind of people.</summary>
    public static string NameKey(string kind) => $"npc.{kind}.name";

    /// <summary>Key of what a kind says when it asks for one of its <see cref="NpcTraits.Errands"/>.</summary>
    public static string ErrandKey(string kind, int errand) => $"npc.{kind}.errand.{errand}";

    /// <summary>Topic of the thanks for an errand.</summary>
    public const string Thanks = "npc.any.thanks";

    /// <summary>Topic of rain that comes from a direction along X (east) and Z (south).</summary>
    public static string ForecastKey(Vector2 from) => "npc.any.forecast." + (MathF.Abs(from.X) > MathF.Abs(from.Y) ? from.X > 0 ? "east" : "west" : from.Y > 0 ? "south" : "north");

    /// <summary>Key of a random line that fits; null when there is none.</summary>
    /// <param name="hasText">Whether the text table has a key.</param>
    /// <param name="rainFrom">Where the next rain comes from; null when none is in sight.</param>
    /// <param name="last">The line said before, which is not repeated when there are others.</param>
    public static string? Pick(CharacterModel model, bool hurt, bool night, bool rain, Func<string, bool> hasText, Random random, string? last = null, Vector2? rainFrom = null)
    {
        var lines = new List<string>();
        if (hurt) Add("npc.any.hurt");
        else
        {
            Add($"npc.{model.Name}");
            if (model.Npc.Resident && night) Add("npc.any.night");
            if (model.Npc.Resident && rain) Add("npc.any.rain");
            if (model.Npc.Resident && rainFrom is { } from) Add(ForecastKey(from));
        }
        if (lines.Count > 1 && last != null) lines.Remove(last);
        return lines.Count == 0 ? null : lines[random.Next(lines.Count)];

        void Add(string topic)
        {
            for (int i = 0; hasText($"{topic}.{i}"); i++) lines.Add($"{topic}.{i}");
        }
    }
}
