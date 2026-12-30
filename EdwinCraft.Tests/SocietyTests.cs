using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Societies;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Tests;

/// <summary>Settlements that live by themselves: their economy, leaders, trade, rounds and saves.</summary>
public sealed class SocietyTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private readonly PlanetAtlas _atlas;
    private readonly BlockRegistry _registry = new();
    private readonly SocietyRules _rules;
    private readonly Economy _economy;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("societies");
    private string SaveFile => Path.Combine(_folder.FullName, SocietyStore.FileName);

    public SocietyTests(PlanetClimateTests.Planet planet)
    {
        _atlas = planet.Atlas;
        _registry.InitializeHeadless();
        _rules = SocietyRules.Load(_registry)!;
        _economy = new(_rules);
    }

    public void Dispose() => _folder.Delete(recursive: true);

    private IReadOnlyList<Settlement> Found() => new SocietyFounding(_atlas, _rules).Found();

    // Works off every job at once, on this thread.
    private sealed class Rounds
    {
        private readonly Queue<IJob> _jobs = new();
        private readonly JobContext _context;
        public SocietyRounds All { get; }

        public Rounds(SocietyRules rules, IReadOnlyList<Settlement> settlements, BlockRegistry registry, int round = 0)
        {
            _context = new(null!, null!, registry);
            All = new(rules, settlements, round, job => { _jobs.Enqueue(job); return true; });
        }

        public void Pass(int rounds, int jobs = int.MaxValue)
        {
            All.Pass(rounds);
            while (jobs-- > 0 && _jobs.TryDequeue(out var job)) job.Execute(_context);
        }
    }

    private byte[] Saved(SocietyRounds rounds)
    {
        SocietyStore.Save(SaveFile, rounds);
        return File.ReadAllBytes(SaveFile);
    }

    private int Good(string id) => _rules.Goods.ToList().FindIndex(good => good.Id == id);
    private int JobAt(string id) => _rules.Jobs.ToList().FindIndex(job => job.Id == id);
    private Land GoodLand => new(400, 150, 1, 1, 24, 200, [.. _rules.Crops.Select(_ => 1f)]);

    // People who all do one job, with plenty to eat and nothing else.
    private Ledger Working(string job, float people = 10)
    {
        var ledger = new Ledger(_rules) { People = people, Forest = 400, Wild = 150 };
        ledger.Stock[_rules.Food] = 100;
        ledger.Shares[JobAt(job)] = 1;
        ledger.Built[_rules.BuildingAt("house")] = 2;
        return ledger;
    }

    [Fact]
    public void CropsGrowAsLongAsThoseOfThePlayer()
    {
        Assert.Equal(510, _rules.Crops.Single(crop => crop.Id == "wheat").Seconds);
        Assert.Equal(360, _rules.Crops.Single(crop => crop.Id == "carrots").Seconds);
        Assert.All(_rules.Crops, crop => Assert.True(crop.Seeds > 1, crop.Id));
    }

    [Theory]
    [InlineData("field", 1)]
    [InlineData("composted_field", 3)]
    public void NoFieldGivesFoodBeforeItIsRipe(string field, float pace)
    {
        var ledger = Working("farmer");
        ledger.Built[_rules.BuildingAt(field)] = 1;
        ledger.Seeds[0] = 20;
        const float step = SocietyRounds.RoundSeconds;
        float eaten = 0, before = ledger.Stock[_rules.Food], seconds = 0;
        while (ledger.Stock[_rules.Food] <= before - eaten + 1e-2f)
        {
            Assert.True(seconds < 5000);
            eaten += ledger.People * step / Economy.DaySeconds;
            _economy.Advance(ledger, GoodLand, step / Economy.DaySeconds, Conditions.Usual);
            seconds += step;
        }
        // Sown at the end of the first step.
        Assert.InRange(seconds - step, _rules.Crops[0].Seconds / pace, _rules.Crops[0].Seconds / pace + 2 * step);
    }

    private float WoodPerDay(Action<Ledger> equip)
    {
        var ledger = Working("forester");
        equip(ledger);
        _economy.Advance(ledger, GoodLand, 0.1f, Conditions.Usual);
        return ledger.Stock[Good("wood")];
    }

    [Fact]
    public void BetterToolsBringMorePerWorkerAndWearOut()
    {
        int axe = _rules.ToolKinds.ToList().IndexOf("axe");
        float bare = WoodPerDay(_ => { }), wooden = WoodPerDay(l => l.ToolsOf(axe, 0) = 10), iron = WoodPerDay(l => l.ToolsOf(axe, 2) = 10);
        Assert.True(bare < wooden && wooden * 1.5f < iron, $"{bare} {wooden} {iron}");
        // One iron axe helps one of them, not all.
        Assert.InRange(WoodPerDay(l => l.ToolsOf(axe, 2) = 1), bare, bare + 0.3f * (iron - bare));

        var ledger = Working("forester");
        (ledger.ToolsOf(axe, 0), ledger.ToolsOf(axe, 2)) = (3, 3);
        _economy.Advance(ledger, GoodLand, 1, Conditions.Usual);
        Assert.True(ledger.ToolsOf(axe, 0) < ledger.ToolsOf(axe, 2) && ledger.ToolsOf(axe, 2) < 3);
    }

    private float FoodAfterDays(string field, Land land, int days)
    {
        var ledger = Working("farmer", people: 6);
        ledger.Built[_rules.BuildingAt(field)] = 1;
        for (int crop = 0; crop < _rules.Crops.Count; crop++) ledger.Seeds[crop] = 40;
        ledger.Stock[_rules.Food] = 60;
        for (int i = 0; i < days * SocietyRounds.RoundsPerDay; i++) _economy.Advance(ledger, land, 1f / SocietyRounds.RoundsPerDay, Conditions.Usual);
        return ledger.Stock[_rules.Food];
    }

    [Fact]
    public void WateredFieldsAndGreenhousesGiveMorePerWorker()
    {
        float field = FoodAfterDays("field", GoodLand, 5), watered = FoodAfterDays("watered_field", GoodLand, 5), greenhouse = FoodAfterDays("greenhouse", GoodLand, 5);
        Assert.True(field < watered && watered < greenhouse, $"{field} {watered} {greenhouse}");
    }

    [Fact]
    public void WhereItIsTooColdOnlyAGreenhouseGivesFood()
    {
        var ice = GoodLand with { Thrives = [.. _rules.Crops.Select(_ => 0f)] };
        Assert.InRange(FoodAfterDays("field", ice, 5), 0, 60 - 6 * 5);
        Assert.True(FoodAfterDays("greenhouse", ice, 5) > 40);
    }

    [Fact]
    public void ForestAndAnimalsGetRareAndComeBack()
    {
        foreach (var (job, left) in new (string, Func<Ledger, float>)[] { ("forester", l => l.Forest / 400), ("hunter", l => l.Wild / 150) })
        {
            var ledger = Working(job, people: 60);
            float Day()
            {
                Array.Clear(ledger.Stock);
                ledger.Stock[_rules.Food] = 50;
                _economy.Advance(ledger, GoodLand, 0.2f, Conditions.Usual);
                return left(ledger);
            }
            for (int i = 0; i < 100; i++) Day();
            float rare = left(ledger);
            Assert.InRange(rare, 0, 0.6f);
            Array.Clear(ledger.Shares);
            for (int i = 0; i < 600; i++) Day();
            Assert.True(left(ledger) > 0.9f && left(ledger) > rare, job);
        }
    }

    [Fact]
    public void ManyWorkersOrOneMakeTheSameWorld()
    {
        const int rounds = 24 * 6;
        var alone = new Rounds(_rules, Found(), _registry);
        alone.Pass(rounds);
        byte[] expected = Saved(alone.All);
        foreach (int workers in new[] { 1, 4 })
        {
            var scheduler = new JobScheduler();
            scheduler.Start(workers, new JobContext(null!, null!, _registry));
            var all = new SocietyRounds(_rules, Found(), 0, job => scheduler.Enqueue(job, JobPriority.Background));
            all.Pass(rounds);
            Assert.True(SpinWait.SpinUntil(() => all.Round == rounds, TimeSpan.FromSeconds(60)));
            Assert.True(scheduler.Stop());
            Assert.Empty(scheduler.Failures);
            Assert.Equal(expected, Saved(all));
        }
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(1)] // In the middle of a round.
    public void SavingAndLoadingChangesNothing(int jobs)
    {
        var before = new Rounds(_rules, Found(), _registry);
        before.Pass(24 * 8);
        before.Pass(1, jobs);
        SocietyStore.Save(SaveFile, before.All);
        int round = SocietyStore.Load(SaveFile, _rules, Found, out var settlements);
        var after = new Rounds(_rules, settlements, _registry, round);
        Assert.Equal(jobs == 1, before.All.Busy);
        foreach (var rounds in new[] { before, after })
        {
            rounds.Pass(24 * 3);
            Assert.Equal(24 * 11 + 1, rounds.All.Round);
        }
        Assert.Equal(Saved(before.All), Saved(after.All));
    }

    [Fact]
    public void AFileOfAnotherPlanetOrABrokenOneIsRefused()
    {
        Assert.Equal(0, SocietyStore.Load(SaveFile, _rules, Found, out var settlements));
        Assert.NotEmpty(settlements);
        File.WriteAllBytes(SaveFile, new byte[100]);
        Assert.Throws<InvalidDataException>(() => SocietyStore.Load(SaveFile, _rules, Found, out _));
        Saved(new SocietyRounds(_rules, Found(), 0, _ => true));
        File.Delete(SaveFile + ".bak");
        Assert.Throws<InvalidDataException>(() => SocietyStore.Load(SaveFile, _rules, () => [.. Found().Skip(1)], out _));
    }

    private Settlement Place(int index, Personality leader, params Neighbour[] neighbours) =>
        new(index, PlaceKind.Village, index * 500, 0, "P" + index, GoodLand, leader, neighbours, Working("farmer", people: 30)) { Round = 1 };

    private Personality Merchant => _rules.Personalities.Single(p => p.Id == "merchant");

    [Fact]
    public void TradeLosesNothingAndMakesNothing()
    {
        Settlement a = Place(0, Merchant, new Neighbour(1, 500)), b = Place(1, Merchant, new Neighbour(0, 500));
        int wood = Good("wood"), iron = Good("iron");
        (a.Ledger.Stock[wood], a.Ledger.Stock[iron], b.Ledger.Stock[wood], b.Ledger.Stock[iron]) = (140, 0, 0, 70);
        a.Beliefs[0] = new(Report.Of(b.Ledger, 0), 0, 0);
        float[] Totals() => [.. Enumerable.Range(0, _rules.Goods.Count).Select(good =>
            a.Ledger.Stock[good] + b.Ledger.Stock[good] + a.Outbox.Concat(b.Outbox).Sum(letter => letter.Cargo[good]))];
        float People() => a.Ledger.People + b.Ledger.People + a.Outbox.Concat(b.Outbox).Sum(letter => letter.People);
        float[] before = Totals();
        float people = People();
        var trade = new Trade(_rules);
        trade.SendCaravan(a);
        void Same()
        {
            for (int good = 0; good < before.Length; good++) Assert.Equal(before[good], Totals()[good], 0.01f);
            Assert.Equal(people, People(), 0.01f);
        }
        var there = Assert.Single(a.Outbox);
        Assert.True(there.Cargo[wood] > 0);
        Same();
        a.Outbox.Clear();
        trade.Receive(b, there);
        var back = Assert.Single(b.Outbox);
        Same();
        b.Outbox.Clear();
        trade.Receive(a, back);
        Same();
        Assert.True(a.Ledger.Stock[iron] > 0 && b.Ledger.Stock[wood] > 0);
        Assert.True(a.Beliefs[0].Trust > 0 && b.Beliefs[0].Last != null);
    }

    [Fact]
    public void AFullStoreSendsTheRestBack()
    {
        Settlement a = Place(0, Merchant, new Neighbour(1, 500)), b = Place(1, Merchant, new Neighbour(0, 500));
        int wood = Good("wood");
        b.Ledger.Stock[wood] = b.Ledger.RoomOf(wood) - 5;
        float[] cargo = new float[_rules.Goods.Count];
        cargo[wood] = 30;
        new Trade(_rules).Receive(b, new Letter(LetterKind.Caravan, 0, 1, 1, 12, cargo, 2, Report.Of(a.Ledger, 0)));
        Assert.Equal(25, Assert.Single(b.Outbox).Cargo[wood], 0.01f);
    }

    [Fact]
    public void ALeaderOnlyKnowsWhatWasSeen()
    {
        byte[] After(float hidden)
        {
            Settlement a = Place(0, Merchant, new Neighbour(1, 500)), b = Place(1, Merchant, new Neighbour(0, 500));
            a.Ledger.Stock[Good("wood")] = 150;
            a.Beliefs[0] = new(Report.Of(b.Ledger, 0), 0.5f, 0);
            // Changes there since, which nobody here saw.
            Array.Fill(b.Ledger.Stock, hidden);
            new Leader(_rules, _economy, new Trade(_rules), new Dealings(_rules, new Trade(_rules))).Decide(a);
            b.Ledger.Stock.AsSpan().Clear();
            return Saved(new SocietyRounds(_rules, [a, b], 1, _ => true));
        }
        Assert.Equal(After(0), After(300));
    }

    [Fact]
    public void APlanetDoesWellByItself()
    {
        var settlements = Found();
        var rounds = new Rounds(_rules, settlements, _registry);
        float before = settlements.Sum(place => place.Ledger.People);
        int hungry = 0;
        const int days = 60;
        for (int day = 0; day < days; day++)
        {
            rounds.Pass(SocietyRounds.RoundsPerDay);
            hungry += settlements.Count(place => place.Hungry);
        }
        Assert.InRange(settlements.Sum(place => place.Ledger.People), before * 1.2f, before * 6);
        Assert.InRange(hungry / (float)(days * settlements.Count), 0, 0.05f);
        Assert.All(settlements, place => Assert.True(place.Ledger.People > 1, $"{place.Name} ({place.Kind}) died out"));
        // Each in its own way, and with things to tell.
        Assert.True(settlements.Count(place => place.Deeds.Exists(deed => deed.Kind == DeedKind.Built)) > settlements.Count / 2);
        Assert.Contains(settlements, place => place.Deeds.Exists(deed => deed.Kind == DeedKind.FirstTrade));
        Assert.All(settlements, place => Assert.All(place.Ledger.Stock, stock => Assert.True(stock >= 0)));
    }

    [Fact]
    public void EverythingHasANameInBothLanguages()
    {
        string[] keys =
        [
            .. _rules.Goods.Select(x => "good." + x.Id), .. _rules.Jobs.Select(x => "job." + x.Id), .. _rules.Jobs.Select(x => "who." + x.Id), "who.none", .. _rules.Tools.Select(x => "tool." + x.Id), .. _rules.Crops.Select(x => "crop." + x.Id),
            .. _rules.Buildings.Select(x => "building." + x.Id), .. _rules.Personalities.Select(x => "leader." + x.Id), "kind.city", "kind.town", "kind.village", "kind.outpost"
        ];
        foreach (string language in new[] { "de", "en" })
        {
            var missing = UiText.Missing(language);
            var texts = UiText.ReadTable(language);
            Assert.All(keys, key => Assert.True(texts.ContainsKey("society." + key) && !missing.ContainsKey("society." + key), $"{language} {key}"));
        }
    }
}
