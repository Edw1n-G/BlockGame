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

    private static readonly Dictionary<string, CharacterModel> Shipped =
        CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters"));

    [Theory]
    [InlineData("cow")]
    [InlineData("chicken")]
    [InlineData("critter")]
    [InlineData("sheep")]
    [InlineData("cow_young")]
    [InlineData("chicken_young")]
    [InlineData("critter_young")]
    [InlineData("sheep_young")]
    public void AnimalBody_HoldsTheMesh(string name)
    {
        var (model, body) = (Shipped[name], Shipped[name].Body);
        var (min, max) = CharacterTests.Bounds(model, new CharacterAnimator(model).Pose);
        Assert.True(max.Z <= body.Front + 0.02f && min.Z >= -body.Back - 0.02f, $"length {min.Z} to {max.Z}");
        Assert.True(max.Y <= body.Height + 0.05f, $"height {max.Y}");
        Assert.True(MathF.Max(max.X, -min.X) <= body.Width / 2 + 0.02f, $"half width {MathF.Max(max.X, -min.X)}");
    }

    // A yard of 5x5 blocks with walls two high: however a cow turns, nose and tail end up outside the walls.
    [Theory]
    [InlineData("cow")]
    [InlineData("chicken")]
    [InlineData("critter")]
    [InlineData("sheep")]
    [InlineData("cow_young")]
    public void AnimalsKeepNoseAndTailOutOfWalls_AndStillWander(string name)
    {
        static bool Yard(int x, int y, int z) => y < 0 || (y < 2 && (x is < 0 or > 4 || z is < 0 or > 4));
        var body = Shipped[name].Body;
        var npc = new Npc(Shipped[name], new Vector3(2.5f, 0, 2.5f), Yard, Nowhere, new Random(5));
        int inside = 0, steps = 60 * 240;
        float farthest = 0;
        for (int i = 0; i < steps; i++)
        {
            npc.Update(1 / 60f);
            var forward = new Vector3(MathF.Sin(npc.Yaw), 0, MathF.Cos(npc.Yaw));
            var feet = npc.Body.Position + new Vector3(0, body.Height * 0.85f, 0);
            foreach (var end in new[] { feet + forward * body.Front, feet - forward * body.Back })
                // A few centimetres: turning is faster than stepping away.
                if (end.X is < -0.1f or > 5.1f || end.Z is < -0.1f or > 5.1f) { inside++; break; }
            farthest = MathF.Max(farthest, Vector3.Distance(npc.Body.Position, npc.Home));
        }
        Assert.True(inside < steps * 0.03, $"in a wall {100.0 * inside / steps:0.0} % of the time");
        Assert.True(farthest > 0.8f, "never went anywhere");
    }

    [Fact]
    public void Chicken_FitsThroughAOneBlockGap_APersonDoesNot()
    {
        // Two high walls along X with a tunnel one block high at z 0.
        static bool Tunnel(int x, int y, int z) => y < 0 || (x == 2 && !(z == 0 && y == 0));
        Assert.True(Walk(Shipped["chicken"]) > 3);
        Assert.True(Walk(Shipped["villager"]) < 2);

        static float Walk(CharacterModel model)
        {
            var body = new Npc(model, new Vector3(0.5f, 0, 0.5f), Tunnel, Nowhere, new Random(1)).Body;
            for (int i = 0; i < 240; i++) body.Step(1 / 60f, new Vector2(1, 0), false);
            return body.Position.X;
        }
    }

    [Fact]
    public void PunchRay_HitsTheWholeLength_TurnedWithTheAnimal()
    {
        var cow = Shipped["cow"].Body;
        var eye = new Vector3(0.9f, 1, -3);
        // Facing +X the head is at x 0.9; facing +Z nothing is there.
        Assert.NotNull(cow.Raycast(eye, Vector3.UnitZ, Vector3.Zero, MathF.PI / 2, 5, 0.1f));
        Assert.Null(cow.Raycast(eye, Vector3.UnitZ, Vector3.Zero, 0, 5, 0.1f));
        Assert.Null(cow.Raycast(eye, Vector3.UnitZ, Vector3.Zero, MathF.PI / 2, 2, 0.1f)); // Out of reach.
        // Over the chicken's head, where a person would be hit.
        var above = new Vector3(0, 1.2f, -2);
        Assert.Null(Shipped["chicken"].Body.Raycast(above, Vector3.UnitZ, Vector3.Zero, 0, 5, 0.1f));
        Assert.Equal(1.6f, CharacterBody.Person.Raycast(above, Vector3.UnitZ, Vector3.Zero, 0, 5, 0.1f)!.Value, 3);
    }

    [Theory]
    [InlineData("""{ "width": 1.2 }""", "width")]
    [InlineData("""{ "height": 2.5 }""", "height")]
    [InlineData("""{ "width": 0.8, "front": 0.2 }""", "front")]
    public void BodyMistakes_AreReported(string body, string word) =>
        Assert.Contains(word, Assert.Throws<FormatException>(() => CharacterModel.Parse(
            $$"""{ "body": {{body}}, "parts": [ { "name": "a" } ] }""", "bad")).Message);

    [Fact]
    public void ShippedAnimals_LiveInHerds_AndHaveACall()
    {
        foreach (string name in new[] { "cow", "chicken", "critter", "sheep" })
        {
            Assert.True(Shipped[name].Npc is { Animal: true, Herd: > 1 }, name);
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Sounds", $"npc_{name}_0.wav")), name);
        }
    }

    // One cow that has been alive for a while, and time to let pass.
    private static (NpcPopulation Population, Npc Cow) Cow(Func<bool>? night = null)
    {
        var population = new NpcPopulation([Kind("cow", """{ "animal": true }""")], Ground, Nowhere, Ground, new Random(4), isNight: night) { MaxAnimals = 1 };
        while (population.Npcs.Count == 0) population.Update(1, Vector3.Zero);
        return (population, population.Npcs[0]);
    }

    private static void Pass(NpcPopulation population, float seconds, Vector3 player, bool food = false)
    {
        for (float t = 0; t < seconds; t += 1 / 60f)
        {
            population.Update(1 / 60f, [player], [food]);
            population.Entities.Tick(1 / 60f);
        }
    }

    [Fact]
    public void AnimalsSleepAtNight_AndWakeWhenDisturbedOrInTheMorning()
    {
        bool night = false;
        var (population, cow) = Cow(() => night);
        Pass(population, 40, Vector3.Zero);
        Assert.False(cow.IsAsleep);
        night = true;
        Pass(population, 30, Vector3.Zero);
        Assert.True(cow.IsAsleep);
        Assert.Equal(NpcAction.Sleep, cow.Action);
        var bed = cow.Body.Position;
        Pass(population, 30, Vector3.Zero);
        Assert.Equal(bed, cow.Body.Position);

        Pass(population, 0.5f, bed + new Vector3(2, 0, 0));
        Assert.False(cow.IsAsleep);
        Pass(population, 30, Vector3.Zero);
        Assert.True(cow.IsAsleep);
        cow.Hit(bed + new Vector3(3, 0, 0), 1);
        Pass(population, 1, Vector3.Zero);
        Assert.Equal(NpcAction.Run, cow.Action);
        Pass(population, 40, Vector3.Zero);
        Assert.True(cow.IsAsleep);
        night = false;
        Pass(population, 0.5f, Vector3.Zero);
        Assert.False(cow.IsAsleep);
    }

    [Fact]
    public void AnimalsComeToFood_AndFollowWhoeverFedThem()
    {
        var (population, cow) = Cow();
        var player = cow.Body.Position + new Vector3(8, 0, 0);
        float Distance() => Vector3.Distance(cow.Body.Position, player);
        Pass(population, 8, player, food: true);
        Assert.InRange(Distance(), Npc.BegDistance - 0.5f, Npc.BegDistance + 0.2f);

        cow.Hit(player + new Vector3(0, 0, 20), 1);
        Assert.False(cow.Feed()); // It runs away first.
        Pass(population, Npc.FleeSeconds + 0.5f, player);
        Assert.True(cow.Feed());
        Assert.False(cow.Feed()); // It still has its mouth full.
        Assert.Equal(Npc.MaxHealth, cow.Health);
        player = cow.Body.Position + new Vector3(0, 0, 8);
        Pass(population, 8, player);
        Assert.InRange(Distance(), Npc.BegDistance - 0.5f, Npc.BegDistance + 0.2f);
        Pass(population, Npc.FedSeconds, player);
        Assert.False(cow.IsFed);
    }

    [Fact]
    public void FedAnimalsStayInTheWorld_WhereTheyWereLed()
    {
        var (population, cow) = Cow();
        Assert.Empty(population.Tame);
        Assert.True(cow.Feed());
        var place = new Vector3(60, 0, 0);
        for (int i = 0; i < 90 && Vector3.Distance(cow.Body.Position, place) > 3; i++)
            Pass(population, 1, cow.Body.Position + Vector3.Normalize(place - cow.Body.Position) * 5, food: true);
        Pass(population, 90, place + new Vector3(12, 0, 0));
        Assert.True(cow.IsTame && !cow.IsFed);
        Assert.True(Vector3.Distance(cow.Body.Position, place) < 25, $"at {cow.Body.Position}");

        // The player leaves, the game is saved and loaded, and the player comes back.
        Pass(population, 2, new Vector3(1000, 0, 0));
        Assert.DoesNotContain(cow, population.Npcs);
        var remembered = Assert.Single(population.Tame);
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            AnimalStore.Save(file, population.Tame);
            var loaded = new NpcPopulation([Kind("cow", """{ "animal": true }""")], Ground, Nowhere, Ground, new Random(1)) { MaxAnimals = 0 };
            loaded.RestoreTame(AnimalStore.Load(file));
            Pass(loaded, 2, new Vector3(1000, 0, 0));
            Assert.Empty(loaded.Npcs);
            loaded.Update(1, remembered.Feet + new Vector3(20, 0, 0));
            var back = Assert.Single(loaded.Npcs);
            Assert.True(back.IsTame);
            Assert.Equal(remembered.Feet, back.Body.Position);
            Assert.Single(loaded.Tame);
            loaded.Clear();
            Assert.Single(loaded.Tame);

            File.WriteAllText(file, "[ {");
            Assert.Throws<InvalidDataException>(() => AnimalStore.Load(file));
        }
        finally { File.Delete(file); }
        Assert.Empty(AnimalStore.Load(file));
    }

    private const string Family = """{ "animal": true, "young": { "scale": 0.5, "head": 1.5, "grows": 100 } }""";

    private static NpcPopulation Restored(Func<int, int, int, bool> solid, CharacterModel cow, params TameAnimal[] animals)
    {
        var population = new NpcPopulation([cow, cow.Young!], solid, Nowhere, Ground, new Random(4)) { MaxAnimals = 0 };
        population.RestoreTame(animals);
        population.Update(1, Vector3.Zero);
        return population;
    }

    [Fact]
    public void YoungAreSmallerFiguresOfTheSameKind()
    {
        foreach (string name in new[] { "cow", "chicken", "critter", "sheep" })
        {
            var (grown, young) = (Shipped[name], Shipped[name + "_young"]);
            Assert.Same(young, grown.Young);
            Assert.Same(grown, young.Grown);
            Assert.Null(young.Young);
            Assert.Equal("npc_" + name, young.Npc.Voice);
            Assert.True(young.Body.Height < grown.Body.Height * 0.7f);
            Assert.True(young.HeadScale > 1);
        }
        foreach (string bad in new[] { """{ "scale": 1 }""", """{ "head": 3 }""", """{ "grows": 0 }""" })
            Assert.Contains("young", Assert.Throws<FormatException>(() => Kind("cow", $$"""{ "young": {{bad}} }""")).Message);
    }

    [Fact]
    public void TwoFedAnimalsHaveOneYoung_ThatStaysWithThemAndGrowsUp()
    {
        var cow = Kind("cow", Family);
        var population = Restored(Ground, cow, new("cow", new Vector3(5.5f, 0, 5.5f)), new("cow", new Vector3(7.5f, 0, 5.5f)));
        Assert.Equal(2, population.Npcs.Count);
        var (one, two) = (population.Npcs[0], population.Npcs[1]);
        var far = new Vector3(-20, 0, 0);
        one.Feed();
        Pass(population, 2, far);
        Assert.Equal(2, population.Npcs.Count); // One alone has none.
        two.Feed();
        Pass(population, 30, far);
        var calf = Assert.Single(population.Npcs, n => n.Animator.Model.Grown != null);
        Assert.Equal(3, population.Tame.Count);
        one.Feed();
        two.Feed();
        Pass(population, 30, far);
        Assert.Equal(3, population.Npcs.Count); // They rest first.
        Assert.True(new[] { one, two }.Min(n => Vector3.Distance(n.Body.Position, calf.Body.Position)) < 8);

        float age = calf.Age;
        Assert.InRange(age, 55, 65);
        Assert.True(calf.Feed());
        Assert.Equal(age + 10, calf.Age, 3);
        Pass(population, 35, far);
        Assert.Equal(3, population.Npcs.Count(n => n.Animator.Model == cow && n.IsTame));
        Assert.Equal(3, population.Entities.Count);
    }

    [Fact]
    public void YoungGrowWhileNobodyIsNear_AndKeepTheirAgeInTheSave()
    {
        var population = Restored(Ground, Kind("cow", Family), new TameAnimal("cow_young", new Vector3(500.5f, 0, 0.5f), 40));
        for (int i = 0; i < 20; i++) population.Update(1, Vector3.Zero);
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            AnimalStore.Save(file, population.Tame);
            Assert.InRange(Assert.Single(AnimalStore.Load(file)).Age, 58, 62);
        }
        finally { File.Delete(file); }
        for (int i = 0; i < 45; i++) population.Update(1, Vector3.Zero);
        population.Update(1, new Vector3(500, 0, 0));
        population.Update(1, new Vector3(500, 0, 0));
        Assert.Equal("cow", Assert.Single(population.Npcs).Kind);
    }

    [Fact]
    public void AYoungOneUnderALowRoofWaitsWithGrowing()
    {
        bool roof = true;
        bool Solid(int x, int y, int z) => y < 0 || (roof && y == 1);
        var cow = Kind("cow", Family);
        var population = new NpcPopulation([cow, cow.Young!], Solid, Nowhere, Ground, new Random(4)) { MaxAnimals = 0 };
        roof = false;
        population.RestoreTame([new TameAnimal("cow_young", new Vector3(5.5f, 0, 5.5f), 99)]);
        population.Update(1, Vector3.Zero);
        roof = true;
        Pass(population, 5, Vector3.Zero);
        Assert.Equal("cow_young", Assert.Single(population.Npcs).Kind);
        roof = false;
        Pass(population, 2, Vector3.Zero);
        Assert.Equal("cow", Assert.Single(population.Npcs).Kind);
    }

    [Fact]
    public void WildHerdsHaveYoung_ButTheyNeverComeAlone()
    {
        var cow = Kind("cow", """{ "animal": true, "herd": 4, "young": {} }""");
        var herds = Enumerable.Range(0, 60).Select(seed => Run(seed, 1, cow, cow.Young!).Npcs).ToList();
        Assert.All(herds, h => Assert.Contains(h, n => n.Animator.Model == cow));
        Assert.Contains(herds, h => h.Any(n => n.Animator.Model == cow.Young));
    }

    private static readonly Vector3 Near = new(5, 0, 0);

    private static NpcPopulation One(string product, List<string> laid, Func<bool> free)
    {
        var population = new NpcPopulation([Kind("hen", $$"""{ "animal": true, "product": {{product}} }""")], Ground, Nowhere, Ground, new Random(4))
        {
            MaxAnimals = 1,
            Lay = (x, y, z, block) =>
            {
                if (!free()) return false;
                laid.Add($"{block} at height {y}");
                return true;
            }
        };
        while (population.Npcs.Count == 0) population.Update(1, Vector3.Zero);
        return population;
    }

    [Fact]
    public void AFedHenLaysOneEgg_WhereThereIsRoom()
    {
        var laid = new List<string>();
        bool free = true;
        var population = One("""{ "block": "core:egg", "seconds": 20 }""", laid, () => free);
        var hen = population.Npcs[0];
        Pass(population, 30, Near);
        Assert.Empty(laid);
        Assert.True(hen.Feed());
        Pass(population, 10, Near);
        Assert.True(hen.Feed()); // Does not start the time again.
        Pass(population, 8, Near);
        Assert.Empty(laid);
        free = false;
        Pass(population, 10, Near);
        Assert.Empty(laid);
        free = true;
        Pass(population, 30, Near);
        Assert.Equal(["core:egg at height 0"], laid);
    }

    [Fact]
    public void AFedCowKeepsHerMilkUntilSomeoneTakesIt_AlsoInASave()
    {
        var laid = new List<string>();
        var population = One("""{ "block": "core:milk", "seconds": 5, "into": "core:jug" }""", laid, () => true);
        var cow = population.Npcs[0];
        Assert.False(cow.TakeProduct());
        cow.Feed();
        Pass(population, 2, Near);
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            AnimalStore.Save(file, population.Tame);
            Assert.InRange(Assert.Single(AnimalStore.Load(file)).ProductIn!.Value, 2.8f, 3.2f);
        }
        finally { File.Delete(file); }
        Pass(population, 10, Near);
        Assert.Empty(laid);
        Assert.True(cow.TakeProduct());
        Assert.False(cow.TakeProduct());
        Assert.Null(Assert.Single(population.Tame).ProductIn);
    }

    [Theory]
    [InlineData("""{ "animal": true, "product": { "block": "core:egg" } }""")]
    [InlineData("""{ "product": { "block": "core:egg", "seconds": 5 } }""")]
    [InlineData("""{ "animal": true, "product": { "block": "core:wool", "seconds": 5, "into": "core:jug", "with": "core:shears" } }""")]
    [InlineData("""{ "animal": true, "product": { "block": "core:egg", "seconds": 5, "count": 2 } }""")]
    public void ProductMistakes_AreReported(string npc) =>
        Assert.Contains("product", Assert.Throws<FormatException>(() => Kind("hen", npc)).Message);

    [Fact]
    public void ShippedProductsAreRealBlocks()
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings());
        var products = Shipped.Values.Select(k => k.Npc.Product).OfType<NpcProduct>().ToList();
        Assert.Equal(["core:egg", "core:milk", "core:wool"], products.Select(p => p.Block).Order());
        Assert.All(Shipped.Values.Select(k => k.Young).OfType<CharacterModel>(), young => Assert.Null(young.Npc.Product));
        Assert.All(products, p => Assert.True(session.BlockRegistry.TryGetBlockId(p.Block, out _) && (p.Tool == null || session.BlockRegistry.TryGetBlockId(p.Tool, out _))));
    }
}
