using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Societies;

/// <summary>What the land around a settlement gives. Never changes.</summary>
/// <param name="Forest">The wood that stands there when nobody cuts it.</param>
/// <param name="Wild">The animals that live there when nobody hunts them, in days of food for one person.</param>
/// <param name="Rock">How well stone can be cut, 1 is good.</param>
/// <param name="Ore">How much ore there is, 1 is good.</param>
/// <param name="MaxHouses">The houses there is room for.</param>
/// <param name="MaxPlots">The plots of field there is room for.</param>
/// <param name="Thrives">By crop: how well it grows there, 0..1.</param>
public sealed record Land(float Forest, float Wild, float Rock, float Ore, int MaxHouses, float MaxPlots, float[] Thrives);

/// <summary>Another settlement that can be reached.</summary>
/// <param name="Way">Blocks along the roads.</param>
/// <param name="Supplied">Whether it is an outpost that lives on what is sent from here.</param>
public readonly record struct Neighbour(int To, float Way, bool Supplied = false);

/// <summary>What someone saw of a settlement: true when they were there, older by every round.</summary>
public sealed record Report(int Round, float People, float[] Stock)
{
    public static Report Of(Ledger ledger, int round) => new(round, ledger.People, [.. ledger.Stock]);
}

/// <summary>What a settlement believes about a neighbour.</summary>
/// <param name="Last">Null as long as nobody was there.</param>
/// <param name="Trust">-1..1, better with every trade.</param>
/// <param name="Sent">The round the last caravan left for it; 0 for none.</param>
public readonly record struct Belief(Report? Last, float Trust, int Sent);

public enum LetterKind { Caravan, Return }

/// <summary>
/// The only way in which settlements act on each other. It takes at least one round, so no settlement ever needs what
/// another does in the same round.
/// </summary>
/// <param name="Arrives">The round in which it is read.</param>
/// <param name="Travel">The rounds it is on its way, so that an answer needs no map.</param>
/// <param name="Cargo">By good.</param>
/// <param name="People">Those who travel with it.</param>
/// <param name="News">The place it comes from, when it left.</param>
public sealed record Letter(LetterKind Kind, int From, int To, int Arrives, int Travel, float[] Cargo, float People, Report News)
{
    /// <summary>Where those who travel with it live, and where they trade.</summary>
    public int Home => Kind == LetterKind.Caravan ? From : To;
    public int Goal => Kind == LetterKind.Caravan ? To : From;
    /// <summary>The round in which it left.</summary>
    public int Left => Arrives - Travel;
}

public enum DeedKind { Built, FirstTrade, Hunger, Grown, NewTools, Helped, Robbed }

/// <summary>Something worth telling about a settlement.</summary>
/// <param name="What">The number of the building, neighbour or quality of tools it is about (the neighbour a caravan was robbed on the way to or from for <see cref="DeedKind.Robbed"/>); the people for <see cref="DeedKind.Grown"/>, the good for <see cref="DeedKind.Helped"/>.</param>
public readonly record struct Deed(int Round, DeedKind Kind, int What);

/// <summary>A settlement at one moment, for showing it while it lives on.</summary>
/// <param name="Beliefs">By neighbour.</param>
/// <param name="Deeds">Oldest first.</param>
/// <param name="Esteem">What they think of the player, -1..1.</param>
public sealed record SettlementView(int Round, Ledger Ledger, IReadOnlyList<Belief> Beliefs, IReadOnlyList<Deed> Deeds, bool Hungry, IReadOnlyList<Order> Orders, float Esteem);

/// <summary>One city, town, village or outpost of the planet: where it is, who leads it, and its <see cref="Ledger"/>.</summary>
public sealed class Settlement(int index, PlaceKind kind, int x, int z, string name, Land land, Personality leader, Neighbour[] neighbours, Ledger ledger)
{
    /// <summary>Its number in <see cref="SocietyRounds.Settlements"/>.</summary>
    public int Index { get; } = index;
    public PlaceKind Kind { get; } = kind;
    public int X { get; } = x;
    public int Z { get; } = z;
    public string Name { get; } = name;
    public Land Land { get; } = land;
    public Personality Leader { get; } = leader;
    /// <summary>Nearest first.</summary>
    public IReadOnlyList<Neighbour> Neighbours { get; } = neighbours;

    // Everything below changes: only a round may write it, and others read it under this lock.
    internal readonly Lock Gate = new();
    public Ledger Ledger { get; } = ledger;
    /// <summary>By building: how many there were on the first day. Those the world generator put up.</summary>
    public IReadOnlyList<int> Founded { get; } = [.. ledger.Built];
    /// <summary>By neighbour.</summary>
    public Belief[] Beliefs { get; } = new Belief[neighbours.Length];
    /// <summary>The round it is in.</summary>
    public int Round { get; internal set; }
    internal List<Letter> Inbox { get; } = [];
    internal List<Letter> Outbox { get; } = [];
    /// <summary>The last deeds, oldest first.</summary>
    internal List<Deed> Deeds { get; } = [];
    /// <summary>The most people it had when that was last told, and whether they are hungry.</summary>
    internal float ToldPeople { get; set; } = ledger.People;
    internal bool Hungry { get; set; }
    /// <summary>What it asks players for, and what it thinks of the one of this world, -1..1 (<see cref="Dealings"/>).</summary>
    internal List<Order> Orders { get; } = [];
    public float Esteem { get; internal set; }

    internal const int MaxDeeds = 24;

    internal void Tell(DeedKind kind, int what)
    {
        if (Deeds.Count == MaxDeeds) Deeds.RemoveAt(0);
        Deeds.Add(new Deed(Round, kind, what));
    }

    /// <summary>What a visitor sees now. May be asked from any thread.</summary>
    public SettlementView Look(SocietyRules rules)
    {
        var copy = new Ledger(rules);
        lock (Gate)
        {
            copy.CopyFrom(Ledger);
            return new SettlementView(Round, copy, [.. Beliefs], [.. Deeds], Hungry, [.. Orders], Esteem);
        }
    }

    internal int NeighbourAt(int settlement)
    {
        for (int i = 0; i < Neighbours.Count; i++) if (Neighbours[i].To == settlement) return i;
        return -1;
    }
}
