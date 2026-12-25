namespace EdwinCraft.Core.Vegetation.Growth;

/// <summary>
/// The life of the tree at one place, as a pure function of the world's time: it grows whether or not anyone is near,
/// dies of old age, stands bare for a while, and a new tree starts in its place. Nothing of it runs or is saved, so
/// everyone who knows the time and the changes sees the same tree.
/// </summary>
/// <param name="Born">Second of the world the first tree here started; negative for trees older than the world.</param>
/// <param name="Crowding">See <see cref="GrowingTree"/>.</param>
public sealed record TreeLife(TreeSpecies Species, uint Seed, double Born, float Crowding = 0)
{
    /// <summary>From this maturity on, <see cref="TreePlacement.StartMaturity"/> means a full-grown tree of any age.</summary>
    private const float FullGrown = 0.92f;

    private readonly GrowthRules _rules = Species.Growth ?? throw new ArgumentException($"{Species.Name} has no growth rules", nameof(Species));

    /// <summary>Seconds one season lasts.</summary>
    public double SeasonSeconds => Species.GrowMinutes * 60.0 / _rules.Seasons;

    /// <summary>Seasons each tree here lives; 0 when it never dies of age.</summary>
    public int LifeSeasons => _rules.Lifespan <= 0 ? 0
        : (int)(_rules.Seasons * _rules.Lifespan * (1 + 0.25f * new TreeRandom(Seed ^ 0x11FE5EEDu).Signed()));

    public static TreeLife Planted(in GeneratedPlant plant, double time, float crowding = 0) => new(plant.Species, plant.Seed, time, crowding);

    /// <summary>A tree the world started with. The full-grown ones get ages from all over their life, so that a wood does not die in one go.</summary>
    public static TreeLife Wild(in GeneratedPlant plant, float crowding = 0)
    {
        var life = new TreeLife(plant.Species, plant.Seed, 0, crowding);
        float seasons = plant.Maturity * life._rules.Seasons;
        if (plant.Maturity >= FullGrown)
        {
            int last = life.LifeSeasons > 0 ? life.LifeSeasons + life._rules.SnagSeasons : life._rules.Seasons * 2;
            float youngest = FullGrown * life._rules.Seasons;
            seasons = youngest + (last - youngest) * new TreeRandom(plant.Seed ^ 0xA6EDu).Float();
        }
        return life with { Born = -seasons * life.SeasonSeconds };
    }

    /// <summary>The tree that stands here at a time.</summary>
    /// <param name="changes">What was done to it, oldest first (<see cref="TreeHistory.ChangesAt"/>); its planting is skipped.</param>
    public TreeMoment At(double now, IReadOnlyList<TreeChange>? changes = null)
    {
        changes ??= [];
        // A client's clock can be a little behind the server that sent the last change.
        if (changes.Count > 0) now = Math.Max(now, changes[^1].Time);
        return LifeSeasons > 0 ? InGenerations(now, changes) : Endless(now, changes);
    }

    private long SeasonsUntil(double time) => (long)(Math.Max(0, time - Born) / SeasonSeconds);

    private TreeMoment InGenerations(double now, IReadOnlyList<TreeChange> changes)
    {
        int life = LifeSeasons, cycle = life + _rules.SnagSeasons;
        var (generation, season) = Place(now);
        var events = new List<GrowthEvent>();
        float roof = 0;
        foreach (var change in changes)
        {
            var (g, s) = Place(change.Time);
            // What was done to an earlier tree is gone with it, but a roof stays.
            if (g == generation) Add(events, change, s);
            else if (change.Kind == TreeChangeKind.Roof) roof = change.Height;
        }
        if (roof > 0) events.Insert(0, new GrowthEvent(0, 0, roof, GrowthEventKind.Roof));
        bool dead = season > life;
        if (dead)
        {
            int at = events.FindIndex(e => e.Season > life);
            events.Insert(at < 0 ? events.Count : at, new GrowthEvent(life, 0, 0, GrowthEventKind.Death));
        }
        uint seed = generation == 0 ? Seed : TreeRandom.Hash(Seed, (uint)generation);
        return new TreeMoment(Species, seed, Crowding, generation, season, dead, events);

        // A tree starts as a sapling that has grown one season.
        (long Generation, int Season) Place(double time)
        {
            long seasons = SeasonsUntil(time);
            return (seasons / cycle, (int)(seasons % cycle) + 1);
        }
    }

    // A tree that never dies hardly changes once it is old, but working out all its seasons would take longer and longer.
    // So it stops at an age, and goes on from there only for as long as it takes to grow back what was cut.
    private TreeMoment Endless(double now, IReadOnlyList<TreeChange> changes)
    {
        var events = new List<GrowthEvent>();
        int season = 1, until = _rules.Seasons * 4;
        long last = 0;
        foreach (var change in changes)
        {
            GrowUntil(change.Time);
            Add(events, change, season);
            until = Math.Max(until, season + _rules.Seasons);
        }
        GrowUntil(now);
        return new TreeMoment(Species, Seed, Crowding, 0, season, false, events);

        void GrowUntil(double time)
        {
            long seasons = Math.Max(last, SeasonsUntil(time));
            season = (int)Math.Min(until, season + (seasons - last));
            last = seasons;
        }
    }

    private static void Add(List<GrowthEvent> events, in TreeChange change, int season)
    {
        if (change.Kind == TreeChangeKind.Cut) events.Add(new GrowthEvent(season, change.Value, change.Height));
        else if (change.Kind == TreeChangeKind.Roof) events.Add(new GrowthEvent(season, 0, change.Height, GrowthEventKind.Roof));
    }
}

/// <summary>A tree at one moment: all it takes to work out its shape. Trees of one species with equal seed, season, crowding and events look the same.</summary>
/// <param name="Generation">How many trees stood here before it.</param>
/// <param name="Season">Its age in seasons, at least 1.</param>
/// <param name="Dead">It died of old age and stands bare.</param>
public sealed record TreeMoment(TreeSpecies Species, uint Seed, float Crowding, long Generation, int Season, bool Dead, IReadOnlyList<GrowthEvent> Events)
{
    public GrowingTree Grow() => GrowingTree.After(Species, Seed, Season, Events, Crowding);
}
