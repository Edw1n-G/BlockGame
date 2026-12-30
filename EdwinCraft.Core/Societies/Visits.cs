namespace EdwinCraft.Core.Societies;

/// <summary>How a settlement was when a player last saw it.</summary>
/// <param name="Built">By building.</param>
public sealed record Visit(int Round, float People, int[] Built, int Tools);

/// <summary>What became different in a settlement while a player was away.</summary>
/// <param name="Rounds">How long that was.</param>
/// <param name="People">More of them, or fewer.</param>
/// <param name="Built">Buildings and how many more of them there are, most first.</param>
/// <param name="Tools">The best tools they have now if they are better than before, else -1.</param>
/// <param name="Hungered">Whether food ran out.</param>
public sealed record News(int Rounds, int People, IReadOnlyList<(int Building, int More)> Built, int Tools, bool Hungered)
{
    /// <summary>Whether it is worth telling: one more or less is not.</summary>
    public bool IsAny => Math.Abs(People) > 1 || Built.Count > 0 || Tools >= 0 || Hungered;
}

/// <summary>Remembers how a player left each settlement, to tell on the next visit what happened meanwhile. One thread only.</summary>
public sealed class Visits(SocietyRules rules)
{
    /// <summary>Who was only behind the next hill has not been away.</summary>
    public const int AwayRounds = SocietyRounds.RoundsPerDay / 2;

    private readonly Dictionary<int, Visit> _last = [];

    /// <summary>By settlement.</summary>
    public IReadOnlyDictionary<int, Visit> Last => _last;

    /// <summary>The player is there. What happened since the last visit if that is a while ago, else null.</summary>
    public News? See(int settlement, SettlementView now)
    {
        var last = _last.GetValueOrDefault(settlement);
        _last[settlement] = new(now.Round, now.Ledger.People, [.. now.Ledger.Built], BestTools(now.Ledger));
        if (last is null || now.Round - last.Round < AwayRounds) return null;
        var built = Enumerable.Range(0, rules.Buildings.Count).Select(kind => (Building: kind, More: now.Ledger.Built[kind] - last.Built[kind]))
            .Where(kind => kind.More > 0).OrderByDescending(kind => kind.More).ToArray();
        int tools = BestTools(now.Ledger);
        return new(now.Round - last.Round, (int)MathF.Round(now.Ledger.People - last.People), built, tools > last.Tools ? tools : -1,
            now.Deeds.Any(deed => deed.Kind == DeedKind.Hunger && deed.Round > last.Round));
    }

    private int BestTools(Ledger ledger)
    {
        for (int quality = rules.Tools.Count - 1; quality >= 0; quality--)
            for (int kind = 0; kind < rules.ToolKinds.Count; kind++) if (ledger.ToolsOf(kind, quality) >= 1) return quality;
        return -1;
    }

    internal void Restore(int settlement, Visit visit) => _last[settlement] = visit;
}
