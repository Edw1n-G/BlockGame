using System.Collections.Concurrent;
using EdwinCraft.Core.Jobs;

namespace EdwinCraft.Core.Societies;

/// <summary>
/// Lets all settlements of a world live, near the player or not, in rounds of <see cref="RoundSeconds"/> on the workers of
/// the <see cref="JobScheduler"/>. A round is cut into jobs that need nothing from each other, since a settlement only
/// changes itself and writes letters; the job that ends last delivers them and begins the next round if one is due. So
/// more cores make it faster, no job ever waits, and the result is the same for any number of workers.
/// </summary>
public sealed class SocietyRounds
{
    public const float RoundSeconds = 25;
    public const int RoundsPerDay = (int)(Economy.DaySeconds / RoundSeconds);
    private const int PlacesPerJob = 32;

    private readonly SocietyRules _rules;
    private readonly Economy _economy;
    private readonly Trade _trade;
    // Leaders keep copies to try on; as many as ever decided at once.
    private readonly ConcurrentBag<Leader> _leaders = [];
    private readonly Func<IJob, bool> _enqueue;

    // Guards the round and the rounds that are due. Taken before the lock of a settlement, never after.
    private readonly Lock _gate = new();
    private int _round, _due, _jobsLeft;

    public SocietyRules Rules => _rules;
    /// <summary>Gifts and orders of players.</summary>
    public Dealings Dealings { get; }
    public IReadOnlyList<Settlement> Settlements { get; }

    /// <param name="round">The round all settlements have finished; those that are behind catch up with it first.</param>
    /// <param name="enqueue">Gives a job to the workers; false when they take no more.</param>
    public SocietyRounds(SocietyRules rules, IReadOnlyList<Settlement> settlements, int round, Func<IJob, bool> enqueue)
    {
        (_rules, Settlements, _round, _enqueue) = (rules, settlements, round, enqueue);
        _economy = new(rules);
        _trade = new(rules);
        Dealings = new(rules, _trade);
        // Saved in the middle of a round: the letters of that round have not been delivered.
        if (settlements.Any(place => place.Round != round || place.Outbox.Count > 0)) (_round, _due) = (round - 1, 1);
    }

    /// <summary>The last round all settlements have finished.</summary>
    public int Round { get { lock (_gate) return _round; } }

    /// <summary>The round the time has come to; it may still be worked on.</summary>
    public int Reached { get { lock (_gate) return _round + _due; } }

    /// <summary>Whether a round is being worked on.</summary>
    public bool Busy { get { lock (_gate) return _jobsLeft > 0; } }

    /// <summary>Makes so many rounds due and begins with them. Returns at once.</summary>
    public void Pass(int rounds)
    {
        lock (_gate)
        {
            _due += rounds;
            if (_jobsLeft == 0) Begin();
        }
    }

    // Under the gate.
    private void Begin()
    {
        if (_due == 0 || Settlements.Count == 0) return;
        int jobs = (Settlements.Count + PlacesPerJob - 1) / PlacesPerJob;
        _jobsLeft = jobs;
        for (int i = 0; i < jobs; i++)
            // The world is closing: the round stays begun, and what is saved knows how far each settlement came.
            if (!_enqueue(new Part(this, i * PlacesPerJob, _round + 1))) return;
    }

    private sealed class Part(SocietyRounds rounds, int first, int round) : IJob
    {
        public void Execute(JobContext context)
        {
            try { rounds.Advance(first, round); }
            finally { rounds.PartEnded(); }
        }
    }

    private void Advance(int first, int round)
    {
        if (!_leaders.TryTake(out var leader)) leader = new(_rules, _economy, _trade, Dealings);
        for (int i = first; i < Math.Min(first + PlacesPerJob, Settlements.Count); i++)
        {
            var place = Settlements[i];
            lock (place.Gate) if (place.Round < round) Advance(place, leader);
        }
        _leaders.Add(leader);
    }

    private void Advance(Settlement place, Leader leader)
    {
        place.Round++;
        for (int i = 0; i < place.Inbox.Count; i++)
        {
            if (place.Inbox[i].Arrives > place.Round) continue;
            var letter = place.Inbox[i];
            place.Inbox.RemoveAt(i--);
            _trade.Receive(place, letter);
        }
        var ledger = place.Ledger;
        int quality = BestTools(ledger);
        int built = _economy.Advance(ledger, place.Land, 1f / RoundsPerDay, Conditions.Usual);
        if (built >= 0) place.Tell(DeedKind.Built, built);
        if (BestTools(ledger) is var better && better > quality && !place.Deeds.Exists(deed => deed.Kind == DeedKind.NewTools && deed.What >= better)) place.Tell(DeedKind.NewTools, better);
        bool hungry = ledger.Stock[_rules.Food] <= 0;
        if (hungry && !place.Hungry) place.Tell(DeedKind.Hunger, 0);
        // Hunger is over when there is food for a day again, not with the first bread.
        place.Hungry = hungry || place.Hungry && ledger.Stock[_rules.Food] < ledger.People;
        if (ledger.People >= place.ToldPeople * 1.25f && ledger.People >= place.ToldPeople + 5)
        {
            place.ToldPeople = ledger.People;
            place.Tell(DeedKind.Grown, (int)ledger.People);
        }
        // Not all leaders in the same round.
        if ((place.Round + place.Index * 7) % RoundsPerDay == 0) leader.Decide(place);
    }

    private int BestTools(Ledger ledger)
    {
        for (int quality = _rules.Tools.Count - 1; quality >= 0; quality--)
            for (int kind = 0; kind < _rules.ToolKinds.Count; kind++)
                if (ledger.ToolsOf(kind, quality) >= 1) return quality;
        return -1;
    }

    private void PartEnded()
    {
        lock (_gate)
        {
            if (--_jobsLeft > 0) return;
            Deliver();
            _round++;
            _due--;
            Begin();
        }
    }

    // Always in the same order, since the order of the letters in an inbox decides who trades first.
    private void Deliver()
    {
        foreach (var place in Settlements)
        {
            foreach (var letter in place.Outbox)
            {
                var to = Settlements[letter.To];
                lock (to.Gate) to.Inbox.Add(letter);
            }
            lock (place.Gate) place.Outbox.Clear();
        }
    }

    /// <summary>The letters on their way now, in no settlement's ledger. May be asked from any thread.</summary>
    public IReadOnlyList<Letter> UnderWay()
    {
        var letters = new List<Letter>();
        foreach (var place in Settlements)
            lock (place.Gate) letters.AddRange(place.Inbox);
        return letters;
    }

    /// <summary>Hands over the settlements between two changes, for saving; <paramref name="save"/> gets the round they are in or on the way to.</summary>
    internal void Read(Action<int> save)
    {
        lock (_gate)
        {
            // No letters are delivered meanwhile, and a settlement that is still working is done in microseconds.
            foreach (var place in Settlements) place.Gate.Enter();
            try { save(Settlements.Count == 0 ? _round : Settlements.Max(place => place.Round)); }
            finally { foreach (var place in Settlements) place.Gate.Exit(); }
        }
    }
}
