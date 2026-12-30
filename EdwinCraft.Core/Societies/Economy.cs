namespace EdwinCraft.Core.Societies;

/// <summary>
/// What the world does to a settlement for the moment, as factors. Weather and natural events are meant to come in here;
/// so far every place always has the usual ones.
/// </summary>
/// <param name="Growth">How fast plants outside grow.</param>
/// <param name="Harvest">How much they give.</param>
/// <param name="Work">How much gets done outside.</param>
public readonly record struct Conditions(float Growth, float Harvest, float Work)
{
    public static Conditions Usual => new(1, 1, 1);
}

/// <summary>
/// How a settlement gets on by itself: people work, plants ripen, everyone eats. It only changes the ledger it is given and
/// asks for nothing else, so the same rules serve for the settlement itself and for what its leader expects.
/// </summary>
public sealed class Economy(SocietyRules rules)
{
    /// <summary>A day of the settlements, as long as the day of the world usually is.</summary>
    public const float DaySeconds = 600;

    // From a tool twice as fast a worker does not get twice as much: they also walk, carry and rest.
    private const float ToolHelp = 0.35f;
    // The blocks a worker breaks per day, which wears the tool.
    private const float BlocksPerDay = 6;
    // Shares per day.
    private const float ForestGrowth = 0.06f, WildGrowth = 0.12f, Births = 0.025f, Starving = 0.05f;
    // People have children when there is food for so many days.
    private const float FoodForChildren = 3;

    /// <summary>How much more a worker gets done with a tool of this speed.</summary>
    public static float HelpOf(float speed) => 1 + ToolHelp * (speed - 1);

    /// <summary>Lets time pass. Returns the building that was finished, or -1.</summary>
    public int Advance(Ledger ledger, Land land, float days, in Conditions conditions)
    {
        ledger.Grow(days * DaySeconds * conditions.Growth);
        float will = days * (0.7f + 0.3f * ledger.Morale), workers = ledger.Workers;
        Span<float> free = stackalloc float[ledger.Tools.Length];
        ledger.Tools.CopyTo(free);
        int finished = -1;
        for (int i = 0; i < rules.Jobs.Count; i++)
        {
            var job = rules.Jobs[i];
            float people = workers * ledger.Shares[i];
            if (people <= 0) continue;
            if (job.At == WorkPlace.Workshop) people = MathF.Min(people, ledger.Seats);
            float work = people * job.PerDay * will * TakeTools(ledger, free, job.Tool, people, days);
            switch (job.At)
            {
                case WorkPlace.Fields: Farm(ledger, land, work * conditions.Work, conditions.Harvest); break;
                case WorkPlace.Forest: ledger.Forest -= Store(ledger, job.Gives, Found(work * conditions.Work, ledger.Forest, land.Forest)); break;
                case WorkPlace.Wild: ledger.Wild -= Store(ledger, job.Gives, Found(work * conditions.Work, ledger.Wild, land.Wild)); break;
                case WorkPlace.Rock: Store(ledger, job.Gives, work * land.Rock * conditions.Work); break;
                case WorkPlace.Ore: Store(ledger, job.Gives, work * land.Ore); break;
                case WorkPlace.Workshop: MakeTools(ledger, work); break;
                case WorkPlace.Site: finished = Build(ledger, work * conditions.Work); break;
            }
        }
        ledger.Forest = Regrow(ledger.Forest, land.Forest, ForestGrowth * days);
        ledger.Wild = Regrow(ledger.Wild, land.Wild, WildGrowth * days);
        Eat(ledger, days);
        return finished;
    }

    // The best tools first, and what wears off them. Returns how much more the workers get done on average.
    private float TakeTools(Ledger ledger, Span<float> free, int kind, float people, float days)
    {
        if (kind < 0) return 1;
        float without = people, help = 0;
        for (int quality = rules.Tools.Count - 1; quality >= 0 && without > 0; quality--)
        {
            var tool = rules.Tools[quality];
            ref float pile = ref free[kind * rules.Tools.Count + quality];
            float taken = MathF.Min(pile, without);
            if (taken <= 0) continue;
            pile -= taken;
            without -= taken;
            help += taken * HelpOf(tool.Speed[kind]);
            if (tool.Uses[kind] > 0) ledger.ToolsOf(kind, quality) = MathF.Max(0, ledger.ToolsOf(kind, quality) - taken * days * BlocksPerDay / tool.Uses[kind]);
        }
        return (help + without) / people;
    }

    // The less is left, the longer one has to look for it.
    private static float Found(float work, float left, float full) => full <= 0 ? 0 : MathF.Min(left, work * MathF.Min(1, full / RichForest) * MathF.Sqrt(MathF.Max(0, left) / full));
    // From so much on, more around does not help.
    private const float RichForest = 200;

    private static float Regrow(float left, float full, float rate) => full <= 0 ? 0 : MathF.Min(full, left + rate * (left + 0.05f * full) * (1 - left / full));

    // Returns what fitted into the store.
    private static float Store(Ledger ledger, int good, float amount)
    {
        float stored = Math.Clamp(ledger.RoomOf(good) - ledger.Stock[good], 0, amount);
        ledger.Stock[good] += stored;
        return stored;
    }

    // Harvesting comes first, then the free plots are sown. Food only ever comes from ripe plots.
    private void Farm(Ledger ledger, Land land, float work, float luck)
    {
        while (work > 1e-4f && ledger.TryHarvest(work, out var cut))
        {
            work -= cut.Plots;
            var crop = rules.Crops[cut.Crop];
            float yield = cut.Plots * YieldOf(land, cut.Crop, rules.Buildings[cut.Field].Field!, luck);
            Store(ledger, rules.Food, yield * crop.Food);
            // More seed than for two times all fields is fed to the chickens.
            ledger.Seeds[cut.Crop] = MathF.Min(ledger.Seeds[cut.Crop] + yield * crop.Seeds, 2 * ledger.Plots + 20);
        }
        // The best fields first.
        for (int field = rules.Buildings.Count - 1; field >= 0 && work > 1e-4f; field--)
        {
            if (rules.Buildings[field].Field is not { } level || ledger.Built[field] == 0) continue;
            float plots = MathF.Min(work, ledger.FreePlots(field));
            if (plots <= 1e-4f) continue;
            int crop = BestCrop(ledger, land, level);
            if (crop < 0) continue;
            plots = MathF.Min(plots, ledger.Seeds[crop]);
            ledger.Seeds[crop] -= plots;
            work -= plots;
            ledger.Sow(new Sowing(crop, field, plots, 0));
        }
    }

    /// <summary>How much of its best harvest a crop gives in a field; 0 where it does not grow.</summary>
    private static float YieldOf(Land land, int crop, FieldLevel field, float luck = 1)
    {
        if (field.Sheltered) return field.Yield;
        float thrives = land.Thrives[crop];
        return thrives <= 0 ? 0 : (0.4f + 0.6f * thrives) * field.Yield * luck;
    }

    private int BestCrop(Ledger ledger, Land land, FieldLevel field)
    {
        int best = -1;
        float most = 0;
        for (int i = 0; i < rules.Crops.Count; i++)
        {
            if (ledger.Seeds[i] < 0.01f) continue;
            float food = YieldOf(land, i, field) * rules.Crops[i].Food / rules.Crops[i].Seconds;
            if (food > most) (most, best) = (food, i);
        }
        return best;
    }

    // Whatever helps the most workers: the best quality there is material for, of the kind most are without.
    private void MakeTools(Ledger ledger, float work)
    {
        var (kind, quality) = NextTool(ledger);
        if (kind < 0) return;
        var tool = rules.Tools[quality];
        float count = work / tool.Effort;
        for (int good = 0; good < tool.Cost.Length; good++) if (tool.Cost[good] > 0) count = MathF.Min(count, ledger.Stock[good] / tool.Cost[good]);
        for (int good = 0; good < tool.Cost.Length; good++) ledger.Stock[good] = MathF.Max(0, ledger.Stock[good] - count * tool.Cost[good]);
        ledger.ToolsOf(kind, quality) += count;
    }

    internal (int Kind, int Quality) NextTool(Ledger ledger)
    {
        var (best, gain) = ((-1, -1), 0.05f);
        for (int kind = 0; kind < rules.ToolKinds.Count; kind++)
        {
            float without = 0;
            for (int i = 0; i < rules.Jobs.Count; i++) if (rules.Jobs[i].Tool == kind) without += ledger.Workers * ledger.Shares[i];
            for (int quality = rules.Tools.Count - 1; quality >= 0; quality--)
            {
                without -= ledger.ToolsOf(kind, quality);
                if (without <= 0) break;
                float help = without * (HelpOf(rules.Tools[quality].Speed[kind]) - 1);
                if (help > gain && CanPay(ledger, rules.Tools[quality].Cost)) (best, gain) = ((kind, quality), help);
            }
        }
        return best;
    }

    internal static bool CanPay(Ledger ledger, float[] cost)
    {
        for (int good = 0; good < cost.Length; good++) if (cost[good] > 0 && ledger.Stock[good] < cost[good]) return false;
        return true;
    }

    private int Build(Ledger ledger, float work)
    {
        if (ledger.Project < 0) return -1;
        ledger.WorkLeft -= work;
        if (ledger.WorkLeft > 0) return -1;
        int building = ledger.Project;
        int before = rules.Buildings[building].Replaces;
        ledger.Built[building]++;
        if (before >= 0) ledger.Replace(before, building);
        (ledger.Project, ledger.WorkLeft) = (-1, 0);
        return building;
    }

    /// <summary>Whether a settlement may begin a building now: material, room, and what it is made from.</summary>
    public bool CanBegin(Ledger ledger, Land land, int building)
    {
        var plan = rules.Buildings[building];
        if (ledger.Project >= 0 || !CanPay(ledger, plan.Cost)) return false;
        if (plan.Replaces >= 0) return ledger.Built[plan.Replaces] > 0;
        if (plan.Housing > 0 && ledger.Housing + plan.Housing > land.MaxHouses * plan.Housing) return false;
        return plan.Field == null || ledger.Plots + plan.Field.Plots <= land.MaxPlots;
    }

    public void Begin(Ledger ledger, int building)
    {
        var plan = rules.Buildings[building];
        for (int good = 0; good < plan.Cost.Length; good++) ledger.Stock[good] -= plan.Cost[good];
        (ledger.Project, ledger.WorkLeft) = (building, plan.Effort);
    }

    private void Eat(Ledger ledger, float days)
    {
        ref float food = ref ledger.Stock[rules.Food];
        float hunger = ledger.People * days;
        if (food < hunger)
        {
            ledger.People -= ledger.People * Starving * days * (1 - food / MathF.Max(1e-6f, hunger));
            ledger.Morale = MathF.Max(0, ledger.Morale - 0.2f * days);
            food = 0;
            return;
        }
        food -= hunger;
        ledger.Morale = MathF.Min(1, ledger.Morale + 0.05f * days);
        float housing = ledger.Housing;
        if (food > FoodForChildren * ledger.People && ledger.People < housing) ledger.People = MathF.Min(housing, ledger.People * (1 + Births * days));
    }
}
