using System.Text.Json;
using System.Text.Json.Serialization;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;

namespace EdwinCraft.Core.Player;

/// <summary>What a walking player has to do for a goal: carry items, or once place, eat or sleep in one of them.</summary>
public enum GoalKind { Have, Placed, Eaten, Slept }

/// <summary>
/// One goal, resolved to block IDs: any of <see cref="Items"/> counts, and <see cref="GoalKind.Have"/> needs
/// <see cref="Count"/> of them together. Its texts are "goal.&lt;id&gt;" and "goal.&lt;id&gt;.hint".
/// </summary>
public sealed record Goal(string Id, GoalKind Kind, IReadOnlyList<ushort> Items, int Count)
{
    public string TitleKey => "goal." + Id;
    public string HintKey => TitleKey + ".hint";
}

/// <summary>Reads the goals that lead a new player through the game, in the order they are meant to be reached.</summary>
public static class Goals
{
    /// <summary>Goal files: <c>Content/&lt;Namespace&gt;/Goals/*.json</c>, each a list of goals.</summary>
    public const string Folder = "Goals";

    private sealed class GoalFile
    {
        public string? Id { get; set; }
        public GoalKind Kind { get; set; }
        public List<string>? Items { get; set; }
        public int Count { get; set; } = 1;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    /// <summary>All goals in namespace and file name order. Items missing from the content are left out, and a goal with none left, too.</summary>
    public static IReadOnlyList<Goal> Load(Func<string, ushort?> idOf, string? contentRoot = null)
    {
        var goals = new List<Goal>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string folder in ContentFolders.Folders(Folder, contentRoot))
        foreach (string file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        foreach (var goal in JsonSerializer.Deserialize<List<GoalFile>>(File.ReadAllText(file), JsonOptions) ?? [])
        {
            if (string.IsNullOrWhiteSpace(goal.Id) || goal.Items is not { Count: > 0 } || goal.Count is <= 0 or > Inventory.MaxCount
                || goal.Kind != GoalKind.Have && goal.Count != 1)
                throw new InvalidDataException($"Goal without an id, items or a possible count in {file}");
            if (!ids.Add(goal.Id)) throw new InvalidDataException($"Goal '{goal.Id}' appears twice, again in {file}");
            ushort[] items = [.. goal.Items.Select(name => idOf(name.Trim().ToLowerInvariant()) ?? 0).Where(id => id != 0)];
            if (items.Length > 0) goals.Add(new Goal(goal.Id, goal.Kind, items, goal.Count));
        }
        return goals;
    }

    /// <inheritdoc cref="Load(Func{string, ushort?}, string?)"/>
    public static IReadOnlyList<Goal> Load(BlockRegistry registry) =>
        Load(name => registry.TryGetBlockId(name, out ushort id) ? id : null);
}
