namespace EdwinCraft.Core.Societies;

/// <summary>Plots of one crop sown at the same time.</summary>
/// <param name="Field">The number of the building it grows in.</param>
/// <param name="Grown">0 when sown, 1 when ripe.</param>
public readonly record struct Sowing(int Crop, int Field, float Plots, float Grown);

/// <summary>
/// All that a settlement has, as numbers: people, stores, tools, buildings, what grows on its fields and in the forest
/// around. It is the same whether a player is near or not; blocks and villagers only show it. Leaders copy it to try out
/// what would happen (<see cref="Economy"/>). By the numbers of <see cref="SocietyRules"/>.
/// </summary>
public sealed class Ledger(SocietyRules rules)
{
    internal const int MaxSowings = 96;

    public float People, Morale = 1;
    /// <summary>Wood that stands around and animals that live there; both grow back.</summary>
    public float Forest, Wild;
    public readonly float[] Stock = new float[rules.Goods.Count];
    /// <summary>The share of the workers in each job; together at most 1.</summary>
    public readonly float[] Shares = new float[rules.Jobs.Count];
    public readonly int[] Built = new int[rules.Buildings.Count];
    /// <summary>By kind times number of classes, plus class.</summary>
    public readonly float[] Tools = new float[rules.ToolKinds.Count * rules.Tools.Count];
    public readonly float[] Seeds = new float[rules.Crops.Count];
    /// <summary>What is being built, -1 for nothing, and the days of work left.</summary>
    public int Project = -1;
    public float WorkLeft;

    private readonly Sowing[] _sown = new Sowing[MaxSowings];
    private int _sowings;
    public ReadOnlySpan<Sowing> Sown => _sown.AsSpan(0, _sowings);

    public void CopyFrom(Ledger other)
    {
        (People, Morale, Forest, Wild, Project, WorkLeft) = (other.People, other.Morale, other.Forest, other.Wild, other.Project, other.WorkLeft);
        other.Stock.CopyTo(Stock, 0);
        other.Shares.CopyTo(Shares, 0);
        other.Built.CopyTo(Built, 0);
        other.Tools.CopyTo(Tools, 0);
        other.Seeds.CopyTo(Seeds, 0);
        other.Sown.CopyTo(_sown);
        _sowings = other._sowings;
    }

    public ref float ToolsOf(int kind, int quality) => ref Tools[kind * rules.Tools.Count + quality];

    // Not everyone works: there are children and old people.
    public float Workers => People * 0.6f;

    public float Housing => Sum(static building => building.Housing);
    /// <summary>Workers for whom there is a place in a workshop.</summary>
    public float Seats => Sum(static building => building.Seats);
    /// <summary>All fields, sown or not.</summary>
    public float Plots => Sum(static building => building.Field?.Plots ?? 0);

    // What fits without a storehouse, in the houses.
    private const float BaseRoom = 80;
    public float RoomOf(int good) => (BaseRoom + Sum(static building => building.Room)) * rules.Goods[good].Room;

    private float Sum(Func<Building, float> of)
    {
        float sum = 0;
        for (int i = 0; i < Built.Length; i++) sum += Built[i] * of(rules.Buildings[i]);
        return sum;
    }

    /// <summary>Plots in the fields of one kind that are free.</summary>
    internal float FreePlots(int field)
    {
        float free = Built[field] * rules.Buildings[field].Field!.Plots;
        foreach (var sowing in Sown) if (sowing.Field == field) free -= sowing.Plots;
        return MathF.Max(0, free);
    }

    /// <summary>Adds plots. What is in the list already is joined so that nothing ripens earlier than it should.</summary>
    internal void Sow(Sowing sowing)
    {
        if (sowing.Plots <= 0) return;
        int nearest = -1;
        float distance = _sowings == MaxSowings ? float.MaxValue : 1e-4f;
        for (int i = 0; i < _sowings; i++)
        {
            if (_sown[i].Crop != sowing.Crop || _sown[i].Field != sowing.Field) continue;
            float apart = MathF.Abs(_sown[i].Grown - sowing.Grown);
            if (apart < distance) (distance, nearest) = (apart, i);
        }
        if (nearest >= 0) _sown[nearest] = _sown[nearest] with { Plots = _sown[nearest].Plots + sowing.Plots, Grown = MathF.Min(_sown[nearest].Grown, sowing.Grown) };
        else if (_sowings < MaxSowings) _sown[_sowings++] = sowing;
    }

    internal void ClearFields() => _sowings = 0;

    /// <summary>Adds what was saved exactly as it was, without joining.</summary>
    internal void Restore(Sowing sowing)
    {
        if (_sowings < MaxSowings) _sown[_sowings++] = sowing;
    }

    /// <summary>A building became another one. What grew in it goes on growing there.</summary>
    internal void Replace(int before, int after)
    {
        Built[before]--;
        if (rules.Buildings[before].Field is not { } old || rules.Buildings[after].Field == null) return;
        float over = -Built[before] * old.Plots;
        foreach (var sowing in Sown) if (sowing.Field == before) over += sowing.Plots;
        for (int i = 0; i < _sowings && over > 1e-3f; i++)
        {
            if (_sown[i].Field != before) continue;
            float moved = MathF.Min(over, _sown[i].Plots);
            over -= moved;
            if (moved < _sown[i].Plots && _sowings < MaxSowings)
            {
                _sown[_sowings++] = _sown[i] with { Plots = _sown[i].Plots - moved };
                _sown[i] = _sown[i] with { Plots = moved, Field = after };
            }
            else _sown[i] = _sown[i] with { Field = after };
        }
    }

    /// <summary>Lets everything grow for so many seconds and joins what became ripe.</summary>
    internal void Grow(float seconds)
    {
        int count = _sowings;
        _sowings = 0;
        for (int i = 0; i < count; i++)
        {
            var sowing = _sown[i];
            float growth = seconds * rules.Buildings[sowing.Field].Field!.Pace / rules.Crops[sowing.Crop].Seconds;
            // The list never gets longer than what was read from it, so nothing unread is overwritten.
            Sow(sowing with { Grown = MathF.Min(1, sowing.Grown + growth) });
        }
    }

    /// <summary>Takes ripe plots of one kind off the fields, at most so many. False when nothing is ripe.</summary>
    internal bool TryHarvest(float most, out Sowing cut)
    {
        cut = default;
        for (int i = 0; i < _sowings; i++)
        {
            if (_sown[i].Grown < 1) continue;
            cut = _sown[i] with { Plots = MathF.Min(most, _sown[i].Plots) };
            float left = _sown[i].Plots - cut.Plots;
            if (left > 1e-3f) _sown[i] = _sown[i] with { Plots = left };
            else
            {
                // The order stays as it is, whatever is harvested.
                _sown.AsSpan(i + 1, _sowings - i - 1).CopyTo(_sown.AsSpan(i));
                _sowings--;
            }
            return cut.Plots > 0;
        }
        return false;
    }
}
