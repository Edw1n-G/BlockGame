using System.Numerics;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Tests;

/// <summary>Animals: herds that appear, stay and flee together, and their own limit beside people.</summary>
public class HerdTests
{
    private static bool Ground(int x, int y, int z) => y < 0;
    private static bool Nowhere(int x, int y, int z) => false;

    private static CharacterModel Kind(string name, string npc) => CharacterModel.Parse(
        $$"""{ "walkSpeed": 1.5, "npc": {{npc}}, "parts": [ { "name": "body" } ], "clips": { "idle": { "length": 1, "keys": {} } } }""", name);

    private static NpcPopulation Run(int seed, int seconds, params CharacterModel[] kinds)
    {
        var population = new NpcPopulation(kinds, Ground, Nowhere, Ground, new Random(seed));
        for (int i = 0; i < seconds; i++) population.Update(1, Vector3.Zero);
        return population;
    }

    [Fact]
    public void HerdMembers_AppearTogether_AndShareAHome()
    {
        var sizes = new HashSet<int>();
        for (int seed = 0; seed < 40; seed++)
        {
            var herd = Run(seed, 1, Kind("cow", """{ "animal": true, "herd": 4 }""")).Npcs;
            sizes.Add(herd.Count);
            Assert.InRange(herd.Count, 1, 4);
            Assert.Equal(herd.Count, herd.Select(n => n.Body.Position).Distinct().Count());
            if (herd.Count == 1) continue;
            Assert.All(herd, n =>
            {
                Assert.Equal(herd[0].Body.Position, n.Home);
                Assert.Equal(herd, n.Herd);
                Assert.True(Vector3.Distance(n.Home, n.Body.Position) <= NpcPopulation.HerdSpread * 1.5f);
            });
        }
        Assert.Contains(4, sizes);
        Assert.True(sizes.Count > 1, "herds differ in size");
    }

    [Fact]
    public void AnimalsAndPeople_HaveSeparateLimits()
    {
        var npcs = Run(3, 400, Kind("cow", """{ "weight": 50, "animal": true, "herd": 8 }"""), Kind("villager", """{ "weight": 1 }""")).Npcs;
        Assert.Equal(NpcPopulation.DefaultMaxAnimals, npcs.Count(n => n.Animator.Model.Npc.Animal));
        Assert.Equal(NpcPopulation.DefaultMaxCount, npcs.Count(n => !n.Animator.Model.Npc.Animal));
    }

    [Fact]
    public void AHit_ScaresTheWholeHerd()
    {
        var herd = Enumerable.Range(0, 40).Select(seed => Run(seed, 1, Kind("cow", """{ "animal": true, "herd": 4 }""")).Npcs).First(n => n.Count == 4);
        var attacker = herd[0].Body.Position + new Vector3(0, 0, -8);
        var before = herd.Select(n => Vector3.Distance(n.Body.Position, attacker)).ToArray();
        Assert.True(herd[0].Hit(attacker, 1));
        for (int i = 0; i < 180; i++) foreach (var n in herd) n.Update(1 / 60f);
        for (int i = 0; i < herd.Count; i++)
            Assert.True(Vector3.Distance(herd[i].Body.Position, attacker) > before[i] + 3, $"member {i} stayed");
        Assert.All(herd.Skip(1), n => Assert.Equal(Npc.MaxHealth, n.Health));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(NpcPopulation.MaxHerd + 1)]
    public void HerdSizeOutOfRange_IsReported(int herd) =>
        Assert.Contains("herd", Assert.Throws<FormatException>(() => Kind("cow", $$"""{ "herd": {{herd}} }""")).Message);

    [Fact]
    public void ShippedAnimals_LiveInHerds_AndHaveACall()
    {
        var models = CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters"));
        foreach (string name in new[] { "cow", "chicken", "critter" })
        {
            Assert.True(models[name].Npc is { Animal: true, Herd: > 1 }, name);
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Sounds", $"npc_{name}_0.wav")), name);
        }
    }
}
