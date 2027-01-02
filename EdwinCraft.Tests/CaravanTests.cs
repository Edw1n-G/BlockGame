using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Societies;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Tests;

/// <summary>Caravans on the roads of a planet: where they are, who walks with them, and what a player does to them.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class CaravanTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private readonly EngineSession _session;
    private readonly SocietyRounds _rounds;
    private readonly Caravans _caravans;
    private readonly Queue<IJob> _jobs = new();

    public CaravanTests(PlanetClimateTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = planet.Atlas.Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: planet.Atlas));
        var rules = SocietyRules.Load(_session.BlockRegistry)!;
        _rounds = new(rules, new SocietyFounding(planet.Atlas, rules).Found(), 0, job => { _jobs.Enqueue(job); return true; });
        _caravans = new(_rounds, planet.Atlas);
        // Every leader has decided once, so the first are on their way.
        Pass(SocietyRounds.RoundsPerDay);
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private void Pass(int rounds)
    {
        _rounds.Pass(rounds);
        var context = new JobContext(null!, null!, _session.BlockRegistry);
        while (_jobs.TryDequeue(out var job)) job.Execute(context);
    }

    private static float Distance(Vector2 a, Vector2 b)
    {
        var way = Directions.Way(new(a.X, 0, a.Y), new(b.X, 0, b.Y));
        return new Vector2(way.X, way.Z).Length();
    }

    private Vector2 PlaceOf(int settlement) => new(_rounds.Settlements[settlement].X, _rounds.Settlements[settlement].Z);

    [Fact]
    public void ARouteFollowsTheRoadOneSees_FromOneSettlementToTheOther()
    {
        int on = 0, all = 0;
        foreach (var place in _rounds.Settlements.Where((_, i) => i % 5 == 0))
        foreach (var neighbour in place.Neighbours.Take(3))
        {
            var route = _caravans.RouteOf(place.Index, neighbour.To)!;
            Assert.Same(route, _caravans.RouteOf(neighbour.To, place.Index));
            Assert.InRange(route.Length, 0.85f * neighbour.Way, 1.15f * neighbour.Way);
            var (first, last) = (Math.Min(place.Index, neighbour.To), Math.Max(place.Index, neighbour.To));
            Assert.True(Distance(PlaceOf(first), route.At(0).Place) < 40);
            Assert.True(Distance(PlaceOf(last), route.At(route.Length).Place) < 40);
            for (float along = 0; along < route.Length; along += 20)
            {
                var (at, ahead) = route.At(along);
                Assert.Equal(1, ahead.Length(), 0.01f);
                all++;
                if (_session.TerrainGenerator.OnPath((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y))) on++;
            }
        }
        Assert.True(on > 0.97f * all, $"{on} of {all}");
    }

    [Fact]
    public void ACaravanGoesFromItsHomeAndArrivesWithItsLetter()
    {
        var letters = _rounds.UnderWay();
        Assert.NotEmpty(letters);
        foreach (var letter in letters.Take(20))
        {
            Caravan At(double now) => _caravans.Near(PlaceOf(letter.From), 20000, now).Single(caravan => caravan.Letter == letter);
            Vector2 Where(double now) => At(now) is var caravan ? caravan.At(caravan.Gone(now)).Place : default;
            Assert.True(Distance(PlaceOf(letter.From), Where(letter.Left)) < 40);
            Assert.True(Distance(PlaceOf(letter.To), Where(letter.Arrives)) < 40);
            Assert.InRange(At(letter.Left).Speed, 1.2f, 3.5f);
            // Seen from where it is, and not from the other side of the planet.
            double middle = letter.Left + letter.Travel / 2.0;
            Assert.Contains(_caravans.Near(Where(middle), 5, middle), caravan => caravan.Letter == letter);
            Assert.DoesNotContain(_caravans.Near(Where(middle) + new Vector2(8000, 8000), 100, middle), caravan => caravan.Letter == letter);
        }
    }

    // On a flat world the road is wherever it is.
    private static NpcPopulation People()
    {
        var kinds = CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters")).Values.OrderBy(kind => kind.Name).ToArray();
        return new(kinds, (_, y, _) => y < 0, (_, _, _) => false, (_, y, _) => y < 0, new Random(1)) { MaxCount = 0, MaxAnimals = 0 };
    }

    // The one with the longest way ahead.
    private Letter Longest() => _rounds.UnderWay().Where(letter => letter.Kind == LetterKind.Caravan && letter.Left == _rounds.Round).MaxBy(letter => letter.Travel)!;

    private (NpcPopulation, CaravanPeople) Follow(Letter letter, double from, double to, NpcPopulation? people = null, CaravanPeople? walkers = null)
    {
        people ??= People();
        walkers ??= new CaravanPeople(_rounds, _caravans, people);
        const float step = 1 / 20f;
        for (double now = from; now < to; now += step / SocietyRounds.RoundSeconds)
        {
            var caravan = new Caravan(letter, _caravans.RouteOf(letter.From, letter.To)!, letter.From > letter.To);
            var at = caravan.At(caravan.Gone(now)).Place;
            // Beside the road, so nobody greets.
            var player = new Vector3(at.X + 8, 0, at.Y + 8);
            walkers.Update(step, player, now);
            people.Update(step, player);
            people.Entities.Tick(step);
        }
        return (people, walkers);
    }

    [Fact]
    public void TwoPeopleWalkWithTheCaravan_AndCarryWhatItBrings()
    {
        var letter = Longest();
        double from = letter.Left + 0.5, to = from + 3;
        var (people, walkers) = Follow(letter, from, to);
        Assert.Equal(CaravanPeople.Carriers, people.Npcs.Count);
        var route = new Caravan(letter, _caravans.RouteOf(letter.From, letter.To)!, letter.From > letter.To);
        var at = route.At(route.Gone(to)).Place;
        Assert.All(people.Npcs, npc =>
        {
            Assert.True(Distance(at, new(npc.Body.Position.X, npc.Body.Position.Z)) < 5, $"{at} {npc.Body.Position}");
            Assert.Equal(NpcAction.Walk, npc.Action);
            Assert.Contains(_rounds.Rules.Goods, good => good.PaysWith == npc.Held);
            Assert.Same(letter, walkers.JourneyOf(npc));
        });
        // Nobody near: they are gone, but the caravan is not.
        walkers.Update(2, new Vector3(at.X + 300, 0, at.Y), to);
        Assert.Empty(people.Npcs);
        Assert.Contains(letter, _rounds.UnderWay());
    }

    [Fact]
    public void WhoIsKnockedOutLosesTheirShare_AndTheirHomeRemembers()
    {
        var letter = Longest();
        double from = letter.Left + 0.5, to = from + 0.4;
        var (people, walkers) = Follow(letter, from, to);
        var victim = people.Npcs[0];
        IReadOnlyList<Core.Player.ItemStack> loot = [];
        for (int hit = 0; hit < Npc.MaxHealth; hit++)
        {
            Assert.Empty(loot);
            Assert.True(victim.Hit(victim.Body.Position + Vector3.UnitX, 1));
            loot = walkers.Hurt(victim);
        }
        Assert.NotEmpty(loot);
        var robbed = _rounds.UnderWay().Single(other => other.From == letter.From && other.To == letter.To && other.Arrives == letter.Arrives);
        Assert.Equal(letter.Cargo.Sum() / 2, robbed.Cargo.Sum(), 0.01f);
        var home = _rounds.Settlements[letter.Home].Look(_rounds.Rules);
        Assert.Equal(Standing.Unwelcome, Dealings.StandingOf(home.Esteem));
        Assert.Contains(home.Deeds, deed => deed.Kind == DeedKind.Robbed);
        // The rest arrives.
        Follow(robbed, to, to + 0.1, people, walkers);
        Assert.Equal(0, victim.Held);
        Assert.NotEqual(0, people.Npcs[1].Held);
        // Its own letter is gone: nothing is taken twice.
        Assert.Null(_rounds.Dealings.Rob(letter, _rounds.Settlements[letter.To], _rounds.Settlements[letter.Home], 1));
    }

    [Fact]
    public void WhoGoesAlongIsThanked_AndTheTradersTurnRound()
    {
        // Food for an hour's walk at least, or nobody thanks.
        var letter = _rounds.UnderWay().Where(l => l.Kind == LetterKind.Caravan && l.Left == _rounds.Round && l.Travel is >= 6 and <= 20).MinBy(l => l.Travel)!;
        Assert.NotNull(letter);
        var (people, walkers) = Follow(letter, letter.Left, letter.Arrives - 0.01);
        int thanks = 0;
        walkers.Accompanied += home => thanks += home.Index == letter.Home ? 1 : 100;
        float before = _rounds.Settlements[letter.Home].Esteem;
        Pass(letter.Arrives - _rounds.Round);
        var back = _rounds.UnderWay().Single(l => l.Kind == LetterKind.Return && l.Home == letter.Home && l.Goal == letter.Goal);
        var walker = people.Npcs[0];
        Follow(back, back.Left, back.Left + 0.5, people, walkers);
        Assert.Equal(1, thanks);
        Assert.True(_rounds.Settlements[letter.Home].Esteem > before);
        Assert.Contains(walker, people.Npcs);
        Assert.Same(back, walkers.JourneyOf(walker));
    }
}
