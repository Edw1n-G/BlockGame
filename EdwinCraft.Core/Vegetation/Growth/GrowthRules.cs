namespace EdwinCraft.Core.Vegetation.Growth;

/// <summary>
/// How a species grows, as the <c>growth</c> object of its file (docs/trees.md). A species without it has only the fixed
/// form of <see cref="TreeSkeleton.Grow"/>. Lengths are blocks, angles degrees; a season is one step of growth.
/// </summary>
public sealed record GrowthRules
{
    /// <summary>Seasons from seed to full-grown; one lasts the species' growMinutes divided by this.</summary>
    public int Seasons { get; init; } = 45;
    /// <summary>Length of one shoot (the piece between two buds) in full strength.</summary>
    public float ShootLength { get; init; } = 0.5f;
    /// <summary>Length of a side shoot as a share of <see cref="ShootLength"/>.</summary>
    public float SideLength { get; init; } = 0.85f;
    /// <summary>Most shoots one bud makes in a season.</summary>
    public int ShootsPerSeason { get; init; } = 2;
    /// <summary>How much growth a bud in full light pays for.</summary>
    public float Vigour { get; init; } = 2.4f;
    /// <summary>Most growth the roots can feed in one season, however much light the crown gets.</summary>
    public float Supply { get; init; } = 420;
    /// <summary>Share of the strength the trunk's tip takes before its side branches, while young and when full-grown: high makes one straight trunk, below 0.5 a spreading crown.</summary>
    public float Lead { get; init; } = 0.6f;
    public float LeadOld { get; init; } = 0.45f;
    /// <summary>The same share for the tips of branches.</summary>
    public float LeadSide { get; init; } = 0.52f;
    /// <summary>Side buds per shoot, and how often one that slept wakes up later without a wound (chance per season).</summary>
    public int Buds { get; init; } = 1;
    public float Waking { get; init; } = 0.05f;
    /// <summary>How often branches fork at most: 1 is branches without twigs.</summary>
    public int Orders { get; init; } = 4;
    /// <summary>Light a leafy shoot takes from the shoots right below it.</summary>
    public float Shade { get; init; } = 0.16f;
    /// <summary>A branch dies when it gathers less light than this for its size.</summary>
    public float Shedding { get; init; } = 0.12f;
    /// <summary>Lowest share of the height where branches stay; those below die once they are a few seasons old.</summary>
    public float ClearTrunk { get; init; } = 0.16f;
    /// <summary>How far branches reach out along themselves, as a share of the height.</summary>
    public float Reach { get; init; } = 0.5f;
    /// <summary>Wood area (square blocks) the light of one shoot adds each season to everything below it: how fast the trunk thickens.</summary>
    public float RingArea { get; init; } = 1.1e-4f;
    public float BranchAngle { get; init; } = 55;
    public float TwigAngle { get; init; } = 42;
    /// <summary>How much every shoot of a branch, or of the trunk, may turn at random.</summary>
    public float Wobble { get; init; } = 22;
    public float TrunkWobble { get; init; } = 9;
    /// <summary>Pull upwards per shoot (negative hangs down), for branches and for the trunk, and the pull to where there is less shade.</summary>
    public float Upturn { get; init; } = 0.12f;
    public float TrunkUpturn { get; init; } = 0.3f;
    public float LightSeeking { get; init; } = 0.22f;
    /// <summary>Seasons a shoot keeps its leaves, and seasons a dead twig stays on the tree (thick wood stays longer).</summary>
    public int LeafSeasons { get; init; } = 3;
    public int DeadSeasons { get; init; } = 5;
    /// <summary>Width of a leaf cluster on a full-size tree.</summary>
    public float LeafSize { get; init; } = 1;
    /// <summary>New stems a felled trunk sends up from its stump; 0 for a species whose stump stays dead.</summary>
    public int StumpStems { get; init; } = 3;

    /// <summary>Age at which a tree dies, in times of <see cref="Seasons"/>, a quarter more or less from tree to tree; 0 for a species that never dies of age.</summary>
    public float Lifespan { get; init; } = 4;
    /// <summary>Seasons a dead tree stands bare before it is gone and a new one starts in its place.</summary>
    public int SnagSeasons { get; init; } = 12;

    /// <summary>The rules with every value inside the range the simulation can work with, so that no file can hang or blow it up.</summary>
    public GrowthRules Clamped() => this with
    {
        Seasons = Math.Clamp(Seasons, 5, 200), ShootLength = Range(ShootLength, 0.05f, 4), SideLength = Range(SideLength, 0.1f, 2),
        ShootsPerSeason = Math.Clamp(ShootsPerSeason, 1, 4), Vigour = Range(Vigour, 0.1f, 10), Supply = Range(Supply, 1, 1500),
        Lead = Range(Lead, 0.05f, 0.95f), LeadOld = Range(LeadOld, 0.05f, 0.95f), LeadSide = Range(LeadSide, 0.05f, 0.95f),
        Buds = Math.Clamp(Buds, 1, 6), Waking = Range(Waking, 0, 1), Orders = Math.Clamp(Orders, 1, 6), Shade = Range(Shade, 0, 1),
        Shedding = Range(Shedding, 0, 1), ClearTrunk = Range(ClearTrunk, 0, 0.9f), Reach = Range(Reach, 0.02f, 2), RingArea = Range(RingArea, 1e-7f, 0.01f),
        BranchAngle = Range(BranchAngle, 0, 170), TwigAngle = Range(TwigAngle, 0, 170), Wobble = Range(Wobble, 0, 90), TrunkWobble = Range(TrunkWobble, 0, 90),
        Upturn = Range(Upturn, -2, 2), TrunkUpturn = Range(TrunkUpturn, 0, 4), LightSeeking = Range(LightSeeking, 0, 2),
        LeafSeasons = Math.Clamp(LeafSeasons, 1, 10), DeadSeasons = Math.Clamp(DeadSeasons, 0, 50), LeafSize = Range(LeafSize, 0.05f, 6),
        StumpStems = Math.Clamp(StumpStems, 0, 6), Lifespan = Lifespan > 0 ? Range(Lifespan, 1.5f, 8) : 0, SnagSeasons = Math.Clamp(SnagSeasons, 0, 50)
    };

    private static float Range(float value, float min, float max) => float.IsNaN(value) ? min : Math.Clamp(value, min, max);
}
