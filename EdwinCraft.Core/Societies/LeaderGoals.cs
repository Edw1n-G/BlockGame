namespace EdwinCraft.Core.Societies;

/// <summary>
/// Something a leader may want. To add one, write a class, put it into <see cref="LeaderGoals.All"/> and give it a weight in
/// the personalities that care about it. Has no state, so every thread may ask it.
/// </summary>
public interface ILeaderGoal
{
    /// <summary>What personalities call it.</summary>
    string Id { get; }

    /// <summary>How good a ledger is for this goal; all goals reach about the same height, near 100 for a village that does well.</summary>
    float Score(Ledger ledger, Land land, SocietyRules rules);
}

public static class LeaderGoals
{
    public static IReadOnlyList<ILeaderGoal> All { get; } = [new PeopleGoal(), new SuppliesGoal(), new ProgressGoal(), new NatureGoal()];
}

/// <summary>Many people, and houses for more.</summary>
internal sealed class PeopleGoal : ILeaderGoal
{
    public string Id => "people";

    public float Score(Ledger ledger, Land land, SocietyRules rules) => 3 * ledger.People + 0.8f * MathF.Min(ledger.Housing, ledger.People * 1.4f);
}

/// <summary>Full stores, best of everything, since the first of a good counts the most.</summary>
internal sealed class SuppliesGoal : ILeaderGoal
{
    public string Id => "supplies";

    public float Score(Ledger ledger, Land land, SocietyRules rules)
    {
        float score = 0;
        for (int i = 0; i < rules.Goods.Count; i++) score += MathF.Log(1 + 3 * MathF.Min(Plenty, ledger.Stock[i] / rules.Goods[i].NeedOf(ledger.People)));
        return 20 * score;
    }

    // From so many times the need on, more is worth nothing.
    private const float Plenty = 2.5f;
}

/// <summary>Good tools and fields, workshops and stores: fewer hands for the same work.</summary>
internal sealed class ProgressGoal : ILeaderGoal
{
    public string Id => "progress";

    public float Score(Ledger ledger, Land land, SocietyRules rules)
    {
        // The help of the tools per worker who could use one.
        float help = 0;
        for (int kind = 0; kind < rules.ToolKinds.Count; kind++)
        {
            float without = ledger.Workers / rules.ToolKinds.Count;
            for (int quality = rules.Tools.Count - 1; quality >= 0 && without > 0; quality--)
            {
                float taken = MathF.Min(without, ledger.ToolsOf(kind, quality));
                without -= taken;
                help += taken * (Economy.HelpOf(rules.Tools[quality].Speed[kind]) - 1);
            }
        }
        float fields = 0;
        for (int i = 0; i < rules.Buildings.Count; i++) if (rules.Buildings[i].Field is { } field) fields += ledger.Built[i] * field.Plots * (field.Pace * field.Yield - 1);
        float people = MathF.Max(5, ledger.People);
        return 60 * help / MathF.Max(1, ledger.Workers) + 12 * MathF.Min(4, fields / people)
            + 20 * MathF.Min(1, ledger.Seats / (people * 0.08f)) + 10 * MathF.Min(2, ledger.RoomOf(rules.Food) / (people * 8));
    }
}

/// <summary>A forest that stands and animals that live in it.</summary>
internal sealed class NatureGoal : ILeaderGoal
{
    public string Id => "nature";

    public float Score(Ledger ledger, Land land, SocietyRules rules) =>
        50 * (Share(ledger.Forest, land.Forest) + Share(ledger.Wild, land.Wild));

    private static float Share(float left, float full) => full <= 0 ? 1 : left / full;
}
