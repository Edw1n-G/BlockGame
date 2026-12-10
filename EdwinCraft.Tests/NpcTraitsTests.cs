using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Terrain.Generation;
using System.Numerics;

namespace EdwinCraft.Tests;

public class NpcTraitsTests
{
    private const string Body = """ "parts": [ { "name": "body", "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 1.6, 0.2] } ] } ] """;

    private static CharacterModel Kind(string name, string? npc) =>
        CharacterModel.Parse("{" + (npc == null ? "" : $"\"npc\": {npc},") + Body + "}", name);

    [Fact]
    public void TheNpcBlockIsReadAndMissingMeansEverywhere()
    {
        var plain = Kind("plain", null);
        Assert.Same(NpcTraits.Default, plain.Npc);
        Assert.True(plain.Npc.SpawnsIn(Biome.Desert) && plain.Npc.SpawnsAt(night: true));

        var owl = Kind("owl", """{ "weight": 2.5, "biomes": ["Forest", "snowy"], "time": "night", "homeRadius": 4, "voice": "hoot" }""");
        Assert.Equal(2.5f, owl.Npc.Weight);
        Assert.Equal([Biome.Forest, Biome.Snowy], owl.Npc.Biomes);
        Assert.True(owl.Npc.SpawnsAt(night: true));
        Assert.False(owl.Npc.SpawnsAt(night: false));
        Assert.False(owl.Npc.SpawnsIn(Biome.Desert));
        Assert.Equal(4, owl.Npc.HomeRadius);
        Assert.Equal("hoot", owl.Npc.Voice);
    }

    [Theory]
    [InlineData("""{ "biomes": ["jungle"] }""", "unknown npc biome")]
    [InlineData("""{ "time": "dusk" }""", "npc time")]
    [InlineData("""{ "weight": 0 }""", "weight")]
    public void BrokenNpcBlocksNameTheProblem(string npc, string message)
    {
        var e = Assert.Throws<FormatException>(() => Kind("bad", npc));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void SpawningPicksOnlyKindsThatFitTheBiomeAndTime()
    {
        var desertDay = Kind("desertDay", """{ "biomes": ["desert"], "time": "day" }""");
        var night = Kind("night", """{ "time": "night" }""");
        bool isNight = false;
        var population = new NpcPopulation([desertDay, night], (_, _, _) => false, (_, _, _) => false, (_, _, _) => false,
            new Random(4), biomeAt: (x, _) => x < 0 ? Biome.Desert : Biome.Meadow, isNight: () => isNight);
        Assert.Same(desertDay, population.PickKind(new Vector3(-5, 0, 0)));
        Assert.Null(population.PickKind(new Vector3(5, 0, 0)));
        isNight = true;
        for (int i = 0; i < 20; i++) Assert.Same(night, population.PickKind(new Vector3(-5, 0, 0)));
    }

    [Fact]
    public void WeightsSetHowOftenAKindIsPicked()
    {
        var common = Kind("common", """{ "weight": 9 }""");
        var rare = Kind("rare", """{ "weight": 1 }""");
        var population = new NpcPopulation([common, rare], (_, _, _) => false, (_, _, _) => false, (_, _, _) => false, new Random(7));
        int rares = Enumerable.Range(0, 2000).Count(_ => population.PickKind(Vector3.Zero) == rare);
        Assert.InRange(rares, 120, 280);
    }

    [Fact]
    public void ShippedNpcsHaveSpawnData()
    {
        var models = CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters"));
        foreach (var (name, model) in models.Where(m => m.Key != "player"))
            Assert.NotSame(NpcTraits.Default, model.Npc);
    }
}
