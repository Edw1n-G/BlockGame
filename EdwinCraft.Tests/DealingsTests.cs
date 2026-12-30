using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Societies;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Tests;

/// <summary>What passes between a settlement and a player, and who of its people does what.</summary>
public sealed class DealingsTests
{
    private readonly BlockRegistry _registry = new();
    private readonly SocietyRules _rules;
    private readonly Dealings _dealings;

    public DealingsTests()
    {
        _registry.InitializeHeadless();
        _rules = SocietyRules.Load(_registry)!;
        _dealings = new(_rules, new Trade(_rules));
    }

    private int Good(string id) => _rules.Goods.ToList().FindIndex(good => good.Id == id);
    private ushort Item(string name) => _registry.TryGetBlockId(name, out ushort id) ? id : throw new ArgumentException(name);

    // Plenty of food and wood, enough stone, no iron.
    private Settlement Village(int people = 40)
    {
        var ledger = new Ledger(_rules) { People = people, Forest = 400, Wild = 150 };
        ledger.Built[_rules.BuildingAt("house")] = 8;
        ledger.Built[_rules.BuildingAt("store")] = 4;
        (ledger.Stock[_rules.Food], ledger.Stock[Good("wood")], ledger.Stock[Good("stone")]) = (900, 90, 55);
        return new Settlement(0, PlaceKind.Village, 0, 0, "Dorf", new Land(400, 150, 1, 1, 24, 200, [.. _rules.Crops.Select(_ => 1f)]), _rules.Personalities[0], [], ledger);
    }

    [Fact]
    public void EverythingEdibleIsFood_AndGoodsKnowTheirItems()
    {
        Assert.Equal((_rules.Food, 1f), _rules.GoodOf(Item("core:bread")));
        Assert.Equal((Good("wood"), 0.25f), _rules.GoodOf(Item("core:wood_planks")));
        Assert.Null(_rules.GoodOf(Item("core:sand")));
        Assert.All(_rules.Goods, good => Assert.NotEqual(0, good.PaysWith));
    }

    [Fact]
    public void AGiftFillsTheStoreUpToItsRoom_AndMakesThePlayerKnown()
    {
        var place = Village();
        int wood = Good("wood");
        Assert.Equal(8, _dealings.Give(place, Item("core:wood_planks"), 8).Taken);
        Assert.Equal(92, place.Ledger.Stock[wood], 0.01f);
        float small = place.Esteem;
        Assert.True(small > 0);
        place.Ledger.Stock[wood] = place.Ledger.RoomOf(wood) - 3.5f;
        Assert.Equal(3, _dealings.Give(place, Item("core:tree_log"), 50).Taken);
        Assert.Equal(0, _dealings.Give(place, Item("core:tree_log"), 50).Taken);
        Assert.Equal(0, _dealings.Give(place, Item("core:sand"), 50).Taken);

        // What is missing counts for more than what they have plenty of.
        Settlement needy = Village(), full = Village();
        _dealings.Give(needy, Item("core:iron_ingot"), 5);
        _dealings.Give(full, Item("core:bread"), 5);
        Assert.True(needy.Esteem > 4 * full.Esteem);
    }

    [Fact]
    public void WhatIsMissingIsAskedFor_AndEveryPartIsPaidFromWhatWasPutAside()
    {
        var place = Village();
        int iron = Good("iron");
        float food = place.Ledger.Stock[_rules.Food];
        _dealings.PlaceOrders(place);
        var order = Assert.Single(place.Orders);
        Assert.Equal((iron, _rules.Food), (order.Good, order.PayGood));
        Assert.Equal(food - _dealings.LeftToPay(order), place.Ledger.Stock[_rules.Food], 0.01f);
        _dealings.PlaceOrders(place);
        Assert.Single(place.Orders);

        ushort ingot = Item("core:iron_ingot");
        Assert.Equal(0, _dealings.Deliver(place, iron, Item("core:bread"), 9).Taken);
        var first = _dealings.Deliver(place, iron, ingot, 2);
        var rest = _dealings.Deliver(place, iron, ingot, 99);
        Assert.Equal((2, (int)order.Amount - 2), (first.Taken, rest.Taken));
        Assert.Equal(Item("core:bread"), rest.Item);
        Assert.Equal(order.Pay, first.Count + rest.Count);
        Assert.Equal(order.Amount, place.Ledger.Stock[iron], 0.01f);
        Assert.Equal(food - order.Pay, place.Ledger.Stock[_rules.Food], 0.01f);
        Assert.Empty(place.Orders);
        Assert.Contains(place.Deeds, deed => deed.Kind == DeedKind.Helped && deed.What == iron);
        Assert.True(Dealings.StandingOf(place.Esteem) >= Standing.Known);
    }

    [Fact]
    public void AnOrderNobodyFulfilsIsGivenUp_AndWhatWasPutAsideReturns()
    {
        var place = Village();
        float food = place.Ledger.Stock[_rules.Food];
        _dealings.PlaceOrders(place);
        var order = Assert.Single(place.Orders);
        int paid = _dealings.Deliver(place, order.Good, Item("core:iron_ingot"), 1).Count;
        place.Round = order.Until;
        // Now they have it.
        place.Ledger.Stock[order.Good] = 100;
        _dealings.PlaceOrders(place);
        Assert.Empty(place.Orders);
        Assert.Equal(food - paid, place.Ledger.Stock[_rules.Food], 0.01f);
    }

    [Fact]
    public void WhoHitsPeopleIsNotWelcomeUntilTheyMakeUpForIt()
    {
        var place = Village(12);
        for (int i = 0; i < 6; i++) _dealings.Hurt(place);
        Assert.Equal(Standing.Unwelcome, Dealings.StandingOf(place.Esteem));
        _dealings.Give(place, Item("core:iron_ingot"), 12);
        Assert.True(Dealings.StandingOf(place.Esteem) > Standing.Unwelcome);
    }

    [Fact]
    public void AsManyPeopleDoAJobAsTheLedgerSays()
    {
        var ledger = Village().Ledger;
        int farmer = 0, smith = _rules.Jobs.ToList().FindIndex(job => job.Id == "smith");
        (ledger.Shares[farmer], ledger.Shares[smith]) = (0.75f, 0.25f);
        var random = new Random(1);
        int[] jobs = [.. Enumerable.Range(0, 4000).Select(_ => Occupations.JobOf(ledger, (ulong)random.NextInt64()))];
        Assert.InRange(jobs.Count(job => job == farmer) / 4000f, 0.42f, 0.48f);
        Assert.InRange(jobs.Count(job => job == smith) / 4000f, 0.13f, 0.17f);
        Assert.InRange(jobs.Count(job => job == -1) / 4000f, 0.37f, 0.43f);
    }

    [Fact]
    public void TheyUseTheBestToolThereIs()
    {
        var ledger = Village().Ledger;
        int forester = _rules.Jobs.ToList().FindIndex(job => job.Id == "forester"), smith = _rules.Jobs.ToList().FindIndex(job => job.Id == "smith");
        Array.Clear(ledger.Tools);
        Assert.Equal(0, Occupations.ToolFor(_rules, ledger, forester));
        ledger.ToolsOf(_rules.Jobs[forester].Tool, 0) = 3;
        ledger.ToolsOf(_rules.Jobs[forester].Tool, 2) = 1;
        Assert.Equal(Item("core:iron_axe"), Occupations.ToolFor(_rules, ledger, forester));
        Assert.Equal(0, Occupations.ToolFor(_rules, ledger, smith));
    }

    [Fact]
    public void PeopleFindTheirWorkAtHomeAndInTheForest()
    {
        var place = Village();
        var tree = new Vector3(30.5f, 0, 9.5f);
        var house = new Residence(0, new(10, 0, 0), new(12, 0, 0), new(15, 0, 0));
        Villager Who(string job)
        {
            Array.Clear(place.Ledger.Shares);
            // Everyone in the house of seed 0 has the first job there is.
            place.Ledger.Shares[_rules.Jobs.ToList().FindIndex(one => one.Id == job)] = 1;
            return new WorkPlaces(_rules, null, _ => place, _ => tree).In(house, 0)!;
        }
        Assert.Equal(tree, Who("forester").Work!.Value.LooksAt);
        Assert.Equal(house.Garden, Who("smith").Work!.Value.Place);
        // Nothing is being built.
        Assert.Null(Who("builder").Work);
        Assert.True(Who("hunter").Work!.Value.Place.X > house.Garden.X + 10);
        Assert.Null(new WorkPlaces(_rules, null, _ => null, _ => tree).In(house, 0));
    }
}
