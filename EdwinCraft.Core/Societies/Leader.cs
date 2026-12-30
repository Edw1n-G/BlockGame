namespace EdwinCraft.Core.Societies;

/// <summary>
/// Decides once a day for a settlement: who does what, what to build, whom to send a caravan and what to ask players for. It tries every choice on a
/// copy of the ledger with the same <see cref="Economy"/> and takes the one its goals like best some days later. Of the
/// others it only knows what the settlement believes. Keeps copies to try on, so every thread needs its own.
/// </summary>
public sealed class Leader(SocietyRules rules, Economy economy, Trade trade, Dealings dealings)
{
    private const int DaysAhead = 12, StepsPerDay = 2;

    private readonly Ledger _tried = new(rules);
    private readonly float[][] _divisions = Divisions(rules);

    // The usual division of labour and those with more hands for one job.
    private static float[][] Divisions(SocietyRules rules)
    {
        float all = MathF.Max(1e-3f, rules.Jobs.Sum(job => job.Usual));
        float[] usual = [.. rules.Jobs.Select(job => job.Usual / all)];
        var divisions = new List<float[]> { usual };
        for (int job = 0; job < usual.Length; job++)
            foreach (float more in (ReadOnlySpan<float>)[0.2f, 0.45f])
            {
                float[] division = [.. usual.Select(share => share * (1 - more))];
                division[job] += more;
                divisions.Add(division);
            }
        return [.. divisions];
    }

    public void Decide(Settlement place)
    {
        var ledger = place.Ledger;
        // First the division of labour, then the building: far fewer tries than all pairs, and the next day may correct it.
        float best = float.MinValue;
        float[] division = _divisions[0];
        foreach (float[] tried in _divisions)
        {
            float value = ValueOf(place, tried, building: -1);
            if (value > best) (best, division) = (value, tried);
        }
        int building = -1;
        for (int i = 0; i < rules.Buildings.Count; i++)
        {
            if (!economy.CanBegin(ledger, place.Land, i)) continue;
            foreach (float[] tried in _divisions)
            {
                // Only divisions near the best one and those with more builders are worth a look.
                if (tried != division && !HasMoreBuilders(tried)) continue;
                float value = ValueOf(place, tried, i);
                if (value > best) (best, division, building) = (value, tried, i);
            }
        }
        division.CopyTo(ledger.Shares, 0);
        if (building >= 0) economy.Begin(ledger, building);
        trade.SendCaravan(place);
        // Last, so that they only ask for what is still missing and promise what is still there.
        dealings.PlaceOrders(place);
    }

    private bool HasMoreBuilders(float[] division)
    {
        for (int i = 0; i < division.Length; i++) if (rules.Jobs[i].At == WorkPlace.Site && division[i] > _divisions[0][i]) return true;
        return false;
    }

    private float ValueOf(Settlement place, float[] division, int building)
    {
        _tried.CopyFrom(place.Ledger);
        division.CopyTo(_tried.Shares, 0);
        if (building >= 0) economy.Begin(_tried, building);
        for (int step = 0; step < DaysAhead * StepsPerDay; step++) economy.Advance(_tried, place.Land, 1f / StepsPerDay, Conditions.Usual);
        float value = 0;
        foreach (var goal in LeaderGoals.All) value += place.Leader.WeightOf(goal.Id) * goal.Score(_tried, place.Land, rules);
        // No leader wants their people to starve, whatever else they want.
        float reserve = 3 * _tried.People - _tried.Stock[rules.Food];
        return reserve > 0 ? value - 20 - 2 * reserve - 10 * MathF.Max(0, place.Ledger.People - _tried.People) : value;
    }
}
