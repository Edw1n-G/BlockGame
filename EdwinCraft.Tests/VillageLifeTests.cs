using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Tests;

public class VillageLifeTests
{
    private static readonly CharacterModel Person = CharacterModel.Parse("""
        { "npc": { "resident": true }, "parts": [ { "name": "body", "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 1.6, 0.2] } ] } ],
          "clips": { "idle": { "length": 1, "keys": {} }, "talk": { "length": 1, "keys": {} } } }
        """, "person");

    private static bool Ground(int x, int y, int z) => y < 0;
    private static bool Nowhere(int x, int y, int z) => false;
    private static readonly Vector3 Square = new(0.5f, 0, 0.5f);
    private const ulong Visitor = 1UL << 39;

    // Houses without walls, 20 blocks from the square.
    private static Residence House(ulong seed, float angle)
    {
        Vector3 At(float distance) => new(MathF.Floor(MathF.Sin(angle) * distance) + 0.5f, 0, MathF.Floor(MathF.Cos(angle) * distance) + 0.5f);
        return new Residence(seed, At(16), At(20), At(25), Square);
    }

    private static NpcPopulation Village(Func<float> time, Func<bool> night, params Residence[] houses) =>
        new([Person], Ground, Nowhere, Ground, new Random(2), isNight: night, housesNear: (_, _) => houses, timeOfDay: time) { MaxCount = 0, MaxAnimals = 0 };

    private static void Run(NpcPopulation population, float seconds, Vector3 player = default)
    {
        for (float t = 0; t < seconds; t += 1 / 60f)
        {
            population.Update(1 / 60f, player);
            population.Entities.Tick(1 / 60f);
        }
    }

    [Fact]
    public void InTheAfternoonEveryoneMeetsAtTheSquare_AndOneOfThemTalks()
    {
        float time = 0.32f;
        var houses = Enumerable.Range(0, 5).Select(i => House((ulong)i + 1, i * 1.2f)).ToArray();
        var population = Village(() => time, () => false, houses);
        Run(population, 5);
        Assert.Equal(5, population.Npcs.Count);
        Assert.All(population.Npcs, n => Assert.Null(n.Meeting));

        time = 0.65f;
        Run(population, 40);
        Assert.All(population.Npcs, n =>
        {
            Assert.True(n.IsMeeting, $"at {n.Body.Position}");
            Assert.InRange(Vector3.Distance(n.Body.Position, Square), 3, 6.5f);
            // It looks at the middle of the circle.
            var centre = n.Meeting!.Value.Centre - n.Body.Position;
            Assert.True(MathF.Abs(Npc.AngleDifference(n.Yaw, CharacterAnimator.YawOf(centre.X, centre.Z))) < 0.1f);
        });
        Assert.Single(population.Npcs.Select(n => n.Meeting!.Value.Centre).Distinct());
        Assert.Equal(5, population.Npcs.Select(n => n.Meeting!.Value.Slot).Distinct().Count());
        Assert.Single(population.Npcs, n => n.Action == NpcAction.Talk);

        time = 0.74f;
        Run(population, 40);
        Assert.All(population.Npcs, n => Assert.True(!n.IsMeeting && Vector3.Distance(n.Body.Position, n.House!.Value.Garden) < 13, $"at {n.Body.Position}"));
    }

    [Fact]
    public void InTheMorningAVisitorStandsWithTheNearestNeighbourWhoIsAtHome()
    {
        var (host, far, visitor) = (House(1, 0), House(2, 3), House(Visitor | 3, 0.9f));
        var population = Village(() => 0.41f, () => false, host, far, visitor);
        Run(population, 40);
        Npc Of(Residence house) => population.Npcs.Single(n => n.House == house);
        Assert.True(Of(host).IsMeeting && Of(visitor).IsMeeting);
        Assert.Null(Of(far).Meeting);
        Assert.InRange(Vector3.Distance(Of(visitor).Body.Position, Of(host).Body.Position), 1.7f, 3.5f);
        Assert.True(Vector3.Distance(Of(visitor).Body.Position, host.Garden) < 2);
    }

    [Fact]
    public void AtNightTheCircleBreaksUp()
    {
        bool night = false;
        var population = Village(() => 0.65f, () => night, House(1, 0), House(2, 2));
        Run(population, 40);
        Assert.All(population.Npcs, n => Assert.True(n.IsMeeting));
        night = true;
        Run(population, 40);
        Assert.All(population.Npcs, n => Assert.True(n.Indoors && n.Meeting == null));
    }

    [Fact]
    public void InTheMorningTheOneWithAFieldReapsWhatIsRipe_AndSowsAgain()
    {
        float time = 0.4f;
        // Three by three plants, two of them ripe.
        var field = new VillageField(-1, 20, 1, 22, 0);
        var ripe = new HashSet<(int, int)> { (-1, 20), (1, 22) };
        var farmer = House(Visitor | 1, 0) with { Field = field };
        var population = Village(() => time, () => false, farmer, House(2, 2));
        population.Fields = new FieldWork((x, y, z) => y == 0 && x is >= -1 and <= 1 && z is >= 20 and <= 22, (x, y, z) => y == 0 && ripe.Contains((x, z)), (x, _, z) => ripe.Remove((x, z)));
        bool worked = false;
        for (int i = 0; i < 40 * 4; i++)
        {
            Run(population, 0.25f);
            foreach (var npc in population.Npcs.Where(n => n.Action == NpcAction.Work))
            {
                worked = true;
                Assert.Equal(farmer, npc.House);
                Assert.InRange(Vector3.Distance(npc.Body.Position, npc.Task!.Value.Target), 0, 1.5f);
            }
        }
        Assert.True(worked);
        Assert.Empty(ripe);
        var worker = population.Npcs.Single(n => n.House == farmer);
        // With nothing ripe left it looks after the others.
        Assert.NotNull(worker.Task);

        time = 0.55f;
        Run(population, 3);
        Assert.Null(worker.Task);
        time = 0.65f;
        Run(population, 40);
        Assert.True(worker.IsMeeting);
    }

    [Fact]
    public void AFieldNobodyCanReachIsLeftAlone()
    {
        // A wall around the field.
        bool Solid(int x, int y, int z) => y < 0 || y < 4 && Math.Max(Math.Abs(x), Math.Abs(z - 21)) == 3;
        var farmer = House(1, 0) with { Garden = new(0.5f, 0, 10.5f), Field = new VillageField(-1, 20, 1, 22, 0) };
        var population = new NpcPopulation([Person], Solid, Nowhere, Solid, new Random(2), housesNear: (_, _) => [farmer with { Door = new(0.5f, 0, 12.5f), Inside = new(0.5f, 0, 14.5f) }], timeOfDay: () => 0.4f)
        {
            MaxCount = 0, MaxAnimals = 0,
            Fields = new FieldWork((_, y, _) => y == 0, (_, y, _) => y == 0, (_, _, _) => Assert.Fail("reaped")),
        };
        Run(population, 40);
        Assert.Null(population.Npcs.Single().Task);
    }

    [Fact]
    public void PeopleOfAVillageOnRealGroundMeet_AndAreHomeAtNight()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Trees = false });
        var terrain = session.TerrainGenerator;
        var chunks = new Dictionary<ChunkCoord, ChunkData>();
        ushort At(int x, int y, int z)
        {
            var coord = new ChunkCoord(x >> 4, y >> 4, z >> 4, 0);
            if (!chunks.TryGetValue(coord, out var blocks)) chunks[coord] = blocks = terrain.GenerateChunk(coord);
            return blocks.GetBlock(x & 15, y & 15, z & 15);
        }
        bool IsFluid(int x, int y, int z) => session.BlockRegistry.IsFluid(At(x, y, z));
        bool IsSolid(int x, int y, int z) => At(x, y, z) != 0 && !IsFluid(x, y, z) && !session.BlockRegistry.IsDoor(At(x, y, z));

        int people = 0, met = 0, villages = 0;
        var lost = new List<string>();
        for (int i = 0; i < 400 && villages < 8; i++)
        {
            var homes = terrain.Structures!.InRegion(i % 20 - 10, i / 20 - 10).Residences;
            if (homes.Count < 2) continue;
            Assert.Single(homes.Select(h => h.Square).Distinct());
            villages++;
            bool night = false;
            var square = homes[0].Square!.Value;
            var population = new NpcPopulation([Person], IsSolid, IsFluid, IsSolid, new Random(i), isNight: () => night,
                housesNear: (_, _) => homes, timeOfDay: () => 0.65f, shapeAt: (x, y, z) => session.BlockRegistry.ShapeTable[At(x, y, z)]) { MaxCount = 0, MaxAnimals = 0 };
            Run(population, 70, square);
            people += population.Npcs.Count;
            met += population.Npcs.Count(n => n.IsMeeting);
            night = true;
            Run(population, 70, square);
            lost.AddRange(population.Npcs.Where(n => !n.Indoors).Select(n => $"{n.House}: at {n.Body.Position}"));
        }
        Assert.Equal(8, villages);
        Assert.True(met >= people * 0.8f, $"{met} of {people} met");
        Assert.True(lost.Count == 0, string.Join("\n", lost));
    }

    [Fact]
    public void FieldsOfRealVillagesHavePeopleWhoReapThem()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1, Worldtype = TestHelpers.SeaWorld, Trees = false });
        var (terrain, registry) = (session.TerrainGenerator, session.BlockRegistry);
        var chunks = new Dictionary<ChunkCoord, ChunkData>();
        var placed = new Dictionary<(int, int, int), ushort>();
        ushort At(int x, int y, int z)
        {
            if (placed.TryGetValue((x, y, z), out ushort block)) return block;
            var coord = new ChunkCoord(x >> 4, y >> 4, z >> 4, 0);
            if (!chunks.TryGetValue(coord, out var blocks)) chunks[coord] = blocks = terrain.GenerateChunk(coord);
            return blocks.GetBlock(x & 15, y & 15, z & 15);
        }
        bool IsFluid(int x, int y, int z) => registry.IsFluid(At(x, y, z));
        bool IsSolid(int x, int y, int z) => registry.IsSolid(At(x, y, z)) && !registry.IsDoor(At(x, y, z));

        int fields = 0, worked = 0;
        for (int i = 0; i < 400 && fields < 6; i++)
        {
            var homes = terrain.Structures!.InRegion(i % 20 - 10, i / 20 - 10).Residences;
            var farms = homes.Where(h => h.Field != null).ToList();
            if (farms.Count == 0) continue;
            Assert.True(farms.Count < homes.Count, "nobody else is left");
            var population = new NpcPopulation([Person], IsSolid, IsFluid, IsSolid, new Random(i), housesNear: (_, _) => homes, timeOfDay: () => 0.4f,
                shapeAt: (x, y, z) => registry.ShapeTable[At(x, y, z)]) { MaxCount = 0, MaxAnimals = 0 };
            placed.Clear();
            population.Fields = FieldWork.In(registry, At, (x, y, z, block) => placed[(x, y, z)] = block);
            Run(population, 70, homes[0].Square!.Value);
            foreach (var field in farms.Select(h => h.Field!.Value).Distinct())
            {
                fields++;
                var sown = placed.Where(p => p.Key.Item1 >= field.MinX && p.Key.Item1 <= field.MaxX && p.Key.Item3 >= field.MinZ && p.Key.Item3 <= field.MaxZ).ToList();
                Assert.All(sown, p => Assert.NotNull(registry.SlowChangeOf(p.Value)));
                if (sown.Count >= 3) worked++;
            }
        }
        Assert.True(fields >= 6 && worked >= fields - 1, $"{worked} of {fields}");
    }

    [Fact]
    public void InTheMorningPeopleGoToTheirWork_WithAToolInTheirHand()
    {
        float time = 0.4f;
        const ushort axe = 7;
        var (forester, idle) = (House(Visitor | 1, 0), House(2, 2));
        var tree = new Vector3(12.5f, 0, 24.5f);
        var population = Village(() => time, () => false, forester, idle);
        population.OccupationOf = house => house == forester ? new Occupation(tree, 1, tree, axe) : null;
        Run(population, 25);
        Npc Of(Residence house) => population.Npcs.Single(n => n.House == house);
        Assert.Equal((NpcAction.Work, axe), (Of(forester).Action, Of(forester).Held));
        Assert.InRange(Vector3.Distance(Of(forester).Body.Position, tree), 0, 2);
        Assert.Equal((null, 0), (Of(idle).Task, Of(idle).Held));
        // It goes to another spot after a while and stays at it.
        var spot = Of(forester).Task!.Value.Spot;
        Run(population, 30);
        Assert.NotEqual(spot, Of(forester).Task!.Value.Spot);

        time = 0.65f;
        Run(population, 40);
        Assert.Equal(0, Of(forester).Held);
        Assert.True(Of(forester).IsMeeting);
    }
}
