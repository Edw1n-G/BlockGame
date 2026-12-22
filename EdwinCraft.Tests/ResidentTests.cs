using EdwinCraft.Core.Common;
using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Tests;

public class ResidentTests
{
    private const string Body = """ "parts": [ { "name": "body", "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 1.6, 0.2] } ] } ] """;

    private static readonly CharacterModel Person = CharacterModel.Parse("""{ "npc": { "resident": true },""" + Body + "}", "person");
    private static readonly CharacterModel Sheep = CharacterModel.Parse("""{ "npc": { "animal": true },""" + Body + "}", "sheep");

    // A room of 7 x 5 blocks with a door in the front wall (z = 0) at x = 0, on flat ground.
    private static bool Ground(int x, int y, int z) => y < 0;
    private static bool Solid(int x, int y, int z) =>
        Ground(x, y, z) || y < 3 && x is >= -4 and <= 4 && z is >= 0 and <= 6 && (x is -4 or 4 || z is 0 or 6) && !(x == 0 && z == 0);
    private static readonly Residence House = new(7, new(0.5f, 0, -5.5f), new(0.5f, 0, -1.5f), new(0.5f, 0, 3.5f));

    private static bool IsInside(Npc npc) => npc.Body.Position is { X: > -3 and < 4, Z: > 1 and < 6 };

    private static NpcPopulation Population(Func<bool> isNight, Func<Vector3, bool>? badWeather = null, params CharacterModel[] kinds) =>
        new(kinds.Length > 0 ? kinds : [Person], Solid, (_, _, _) => false, Solid, new Random(3), isNight: isNight,
            housesNear: (place, distance) => Vector3.Distance(place, House.Door) <= distance ? [House] : [], badWeather: badWeather)
        { MaxCount = 0, MaxAnimals = 0 };

    private static void Run(NpcPopulation population, float seconds, Vector3 player, Action<Npc>? each = null)
    {
        for (float t = 0; t < seconds; t += 1 / 60f)
        {
            population.Update(1 / 60f, player);
            population.Entities.Tick(1 / 60f);
            if (population.Npcs.Count > 0) each?.Invoke(population.Npcs[0]);
        }
    }

    [Fact]
    public void AHouseHasOnePerson_WhoStaysInFrontOfItByDay()
    {
        var population = Population(() => false, null, Sheep, Person);
        Run(population, 120, new Vector3(20, 0, -20), npc =>
            Assert.True(Vector3.Distance(npc.Body.Position, House.Garden) < 14, $"at {npc.Body.Position}"));
        Assert.Same(Person, Assert.Single(population.Npcs).Animator.Model);

        Run(population, 1, new Vector3(200, 0, 0));
        Assert.Empty(population.Npcs);
    }

    [Fact]
    public void ItGoesInsideAtNight_AndComesOutInTheMorning()
    {
        bool night = false;
        var population = Population(() => night);
        var player = new Vector3(20, 0, -20);
        for (int day = 0; day < 5; day++)
        {
            Run(population, 25 + day * 7, player);
            var resident = Assert.Single(population.Npcs);
            night = true;
            Run(population, 40, player);
            Assert.True(resident.Indoors && IsInside(resident), $"evening {day}: at {resident.Body.Position}");
            Run(population, 20, player, npc => Assert.True(IsInside(npc)));
            night = false;
            Run(population, 15, player);
            Assert.False(resident.Indoors);
        }
    }

    [Fact]
    public void WhoeverMovesInAtNightOrInRainIsAlreadyInside()
    {
        foreach (var population in new[] { Population(() => true), Population(() => false, place => place == House.Door) })
        {
            Run(population, 0.1f, new Vector3(20, 0, -20));
            Assert.True(IsInside(Assert.Single(population.Npcs)));
        }
    }

    [Fact]
    public void ResidentsFindTheirWayHomeOnRealGround()
    {
        using var session = new EngineSession(new GameSettings { Trees = false });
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

        var lost = new List<string>();
        int houses = 0;
        for (int i = 0; i < 400 && houses < 40; i++)
        {
            if (terrain.Structures!.InRegion(i % 20 - 10, i / 20 - 10).Sites.FirstOrDefault()?.Residence is not { } home) continue;
            houses++;
            bool night = false;
            var population = new NpcPopulation([Person], IsSolid, IsFluid, IsSolid, new Random(i), isNight: () => night,
                housesNear: terrain.Structures.ResidencesNear) { MaxCount = 0, MaxAnimals = 0 };
            Run(population, 40, home.Garden);
            night = true;
            Run(population, 60, home.Garden);
            var resident = population.Npcs.Single(n => n.House == home);
            if (!resident.Indoors) lost.Add($"{home}: at {resident.Body.Position}");
        }
        Assert.True(lost.Count == 0, string.Join("\n", lost));
        Assert.Equal(40, houses);
    }

    [Fact]
    public void ShippedHousesGetFittingPeople_AlwaysTheSame()
    {
        var kinds = CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters")).Values.OrderBy(k => k.Name).ToArray();
        string Who(Biome biome, ulong seed) => new NpcPopulation(kinds, Solid, Solid, Solid, biomeAt: (_, _) => biome)
            .PickResident(House with { Seed = seed << 48 })!.Name;
        string[] Everyone(Biome biome) => [.. Enumerable.Range(0, 64).Select(i => Who(biome, (ulong)i << 10)).Distinct().Order()];
        Assert.Equal(["official", "villager", "witch"], Everyone(Biome.Meadow));
        Assert.Equal(["witch"], Everyone(Biome.Snowy));
        Assert.Equal(["official", "villager", "witch"], Everyone(Biome.Desert)); // Nobody's own biome: anyone who lives in houses.
        Assert.Equal(Who(Biome.Meadow, 40000), Who(Biome.Meadow, 40000));
    }

    [Fact]
    public void TheWayIntoEveryShippedHouseIsFree()
    {
        using var session = new EngineSession(new GameSettings());
        var placement = session.TerrainGenerator.Structures!;
        var seen = new HashSet<string>();
        for (int x = -12; x < 12; x++)
            for (int z = -12; z < 12; z++)
            {
                if (placement.InRegion(x, z).Sites is not [{ Residence: { } home } site, ..]) continue;
                seen.Add(site.Structure.Definition.Name);
                Assert.Contains(home, placement.ResidencesNear(home.Garden, 10));
                Assert.DoesNotContain(home, placement.ResidencesNear(home.Garden + new Vector3(60, 0, 0), 10));
                for (float t = 0; t <= 1; t += 0.05f)
                {
                    var at = Vector3.Lerp(home.Door, home.Inside, t);
                    int bx = (int)MathF.Floor(at.X) - site.X, bz = (int)MathF.Floor(at.Z) - site.Z;
                    if (bx < 0 || bz < 0 || bx >= site.SizeX || bz >= site.SizeZ) continue;
                    for (int y = 1; y <= 2; y++)
                        Assert.True(site.At(bx, y, bz) is var block && (block == 0 || session.BlockRegistry.IsDoor((ushort)block)), $"{site.Structure.Definition.Name} turned {site.Turns}: block in the way at {bx} {y} {bz}");
                }
            }
        Assert.Equal(["brick_house", "cottage", "desert_house", "igloo", "log_cabin"], seen.Order());
    }
}
