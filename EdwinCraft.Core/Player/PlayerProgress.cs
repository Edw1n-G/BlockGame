namespace EdwinCraft.Core.Player;

/// <summary>Which <see cref="Goals"/> a player reached in this world, and their <see cref="PlayerStats"/>.</summary>
public sealed class PlayerProgress(IReadOnlyList<Goal> goals, PlayerStats? stats = null, IEnumerable<string>? reached = null)
{
    // Also holds ids that are no goals now, so a content folder that is missing once does not undo them.
    private readonly HashSet<string> _reached = new(reached ?? [], StringComparer.Ordinal);

    public IReadOnlyList<Goal> Goals { get; } = goals;
    public PlayerStats Stats { get; } = stats ?? new();
    public IReadOnlyCollection<string> ReachedIds => _reached;

    public bool IsReached(Goal goal) => _reached.Contains(goal.Id);

    /// <summary>The first goal that is not reached yet, or null when all are.</summary>
    public Goal? Next => Goals.FirstOrDefault(goal => !IsReached(goal));

    /// <summary>How many of a <see cref="GoalKind.Have"/> goal's items are carried, at most its count.</summary>
    public static int Carried(Goal goal, Inventory inventory) => Math.Min(goal.Count, goal.Items.Sum(inventory.Count));

    /// <summary>Looks at what the player carries; returns the goals this reached just now.</summary>
    public IReadOnlyList<Goal> Look(Inventory inventory) =>
        Reach(goal => goal.Kind == GoalKind.Have && Carried(goal, inventory) == goal.Count);

    /// <summary>The player placed, ate or slept in <paramref name="item"/>; returns the goals this reached just now.</summary>
    public IReadOnlyList<Goal> Did(GoalKind kind, ushort item) =>
        Reach(goal => goal.Kind == kind && kind != GoalKind.Have && goal.Items.Contains(item));

    private List<Goal> Reach(Func<Goal, bool> fulfilled)
    {
        List<Goal> now = [.. Goals.Where(goal => !IsReached(goal) && fulfilled(goal))];
        foreach (var goal in now) _reached.Add(goal.Id);
        return now;
    }
}
