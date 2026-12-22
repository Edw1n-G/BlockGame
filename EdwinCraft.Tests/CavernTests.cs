using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

public class CavernTests
{
    private static List<CavernSite> Sites(EngineSession session, int reach = 6)
    {
        var sites = new List<CavernSite>();
        for (int x = -reach; x < reach; x++)
        for (int z = -reach; z < reach; z++)
            if (session.TerrainGenerator.Caverns!.InRegion(x, z) is { } site) sites.Add(site);
        return sites;
    }

    /// <summary>The generated blocks around a cavern, read by world position.</summary>
    private static Func<int, int, int, ushort> Blocks(EngineSession session)
    {
        var chunks = new Dictionary<ChunkCoord, EdwinCraft.Core.Terrain.ChunkData>();
        return (x, y, z) =>
        {
            var coord = new ChunkCoord(x >> 4, y >> 4, z >> 4, 0);
            if (!chunks.TryGetValue(coord, out var chunk)) chunks[coord] = chunk = session.TerrainGenerator.GenerateChunk(coord);
            return chunk.GetBlock(x & 15, y & 15, z & 15);
        };
    }

    [Fact]
    public void EveryShippedKindIsFoundInsideItsRegion()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        Assert.Equal(CavernDefinition.Shipped.Count, Cavern.Resolve(CavernDefinition.Shipped, session.BlockRegistry).Count);
        var sites = Sites(session, 9);
        Assert.InRange(sites.Count, 50, 200);
        Assert.Equal(CavernDefinition.Shipped.Select(d => d.Name), sites.Select(s => s.Cavern.Definition.Name).Distinct().Order(StringComparer.Ordinal));
        foreach (var site in sites)
        {
            Assert.Equal(CavernPlacement.Region(site.Min.X), CavernPlacement.Region(site.Max.X));
            Assert.Equal(CavernPlacement.Region(site.Min.Z), CavernPlacement.Region(site.Max.Z));
            Assert.True(site.Mouth.Y > TerrainGenerator.SeaLevel);
        }
    }

    [Fact]
    public void NoWaterStandsOpenBesideTheDryRooms()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var registry = session.BlockRegistry;
        foreach (var site in Sites(session).Take(60))
        {
            var block = Blocks(session);
            int air = 0;
            for (int x = site.Min.X; x <= site.Max.X; x++)
            for (int z = site.Min.Z; z <= site.Max.Z; z++)
            for (int y = site.Min.Y; y < TerrainGenerator.SeaLevel; y++)
            {
                if (block(x, y, z) != 0) continue;
                air++;
                foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, 0, 1), (0, 0, -1) })
                    Assert.False(registry.IsFluid(block(x + dx, y + dy, z + dz)), $"{site.Cavern.Definition.Name}: open water beside {x} {y} {z}");
            }
            Assert.True(air > 3000, $"{site.Cavern.Definition.Name} at {site.Rooms[0].Middle} has only {air} open blocks");
        }
    }

    [Fact]
    public void ThePlayerCanWalkFromTheMouthToTheFloorAndBack()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var registry = session.BlockRegistry;
        foreach (var site in Sites(session).Take(60))
        {
            var block = Blocks(session);
            bool Free(int x, int y, int z) => !registry.IsSolid(block(x, y, z));
            bool Stands(int x, int y, int z) => !Free(x, y - 1, z) && Free(x, y, z) && Free(x, y + 1, z);
            (int X, int Y, int Z) Below(Vector3 p)
            {
                var (x, y, z) = ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z));
                for (int down = 0; down < 6; down++) if (Stands(x, y - down, z)) return (x, y - down, z);
                throw new InvalidOperationException($"no ground under {p}");
            }
            var start = Below(site.Mouth);
            var goal = Below(site.Way[0]);
            var seen = new HashSet<(int, int, int)> { start };
            var open = new Queue<(int X, int Y, int Z)>(seen.Select(s => (s.Item1, s.Item2, s.Item3)));
            while (open.Count > 0 && !seen.Contains(goal))
            {
                var (x, y, z) = open.Dequeue();
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    for (int dy = -1; dy <= 1; dy++)
                        if (Stands(x + dx, y + dy, z + dz) && (dy < 1 || Free(x, y + 2, z)) && (dy > -1 || Free(x + dx, y + 1, z + dz))
                            && site.Meets(x + dx, y, z + dz, x + dx, y, z + dz) && seen.Add((x + dx, y + dy, z + dz)))
                            open.Enqueue((x + dx, y + dy, z + dz));
            }
            Assert.True(seen.Contains(goal), $"{site.Cavern.Definition.Name}: no way from {site.Mouth} to {site.Way[0]}");
        }
    }

    [Fact]
    public void ChunksComeOutTheSameInAnyOrder()
    {
        using var first = new EngineSession(new GameSettings { Seed = 5 });
        using var second = new EngineSession(new GameSettings { Seed = 5 });
        var site = Sites(first)[0];
        var coords = new List<ChunkCoord>();
        for (int x = site.Min.X >> 4; x <= site.Max.X >> 4; x++)
        for (int y = site.Min.Y >> 4; y <= site.Max.Y >> 4; y++)
        for (int z = site.Min.Z >> 4; z <= site.Max.Z >> 4; z++) coords.Add(new ChunkCoord(x, y, z, 0));
        var expected = coords.Select(c => first.TerrainGenerator.GenerateChunk(c).Blocks ?? []).ToArray();
        coords.Reverse();
        var actual = coords.AsParallel().AsOrdered().Select(c => second.TerrainGenerator.GenerateChunk(c).Blocks ?? []).ToArray();
        Array.Reverse(actual);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void NothingGrowsInAMouth()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var generator = new VegetationGenerator(session.TerrainGenerator, TreeSpecies.LoadAll());
        int plants = 0;
        foreach (var site in Sites(session).Take(60))
            foreach (var plant in generator.Generate(VegetationTile.Of((int)site.Mouth.X, (int)site.Mouth.Y, (int)site.Mouth.Z)))
            {
                plants++;
                Assert.False(Vector3.Distance(new Vector3(plant.X, plant.Y, plant.Z), site.Mouth) < CavernSite.WayRadius + 0.5f, $"{plant.Species.Name} in the mouth at {site.Mouth}");
            }
        Assert.True(plants > 0);
    }

    [Fact]
    public void OnForNewWorldsOffForOldOnesAndBenchmarks()
    {
        var settings = new GameSettings();
        Assert.True(settings.Caverns);
        Assert.False(new GameSettings { Caverns = false }.Clone().Caverns);
        new WorldManifest { Seed = 1 }.ApplyTo(settings);
        Assert.False(settings.Caverns);
        WorldManifest.From(new GameSettings()).ApplyTo(settings);
        Assert.True(settings.Caverns);
        Assert.False(EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().Caverns);
        Assert.False(EdwinCraft.Benchmarks.Workloads.WorkloadCatalog.Settings().Caverns);
        using var without = new EngineSession(new GameSettings { Caverns = false });
        Assert.Null(without.TerrainGenerator.Caverns);
    }

    [Fact]
    public void FilesAreCheckedAndUnknownBlocksLeaveACavernOut()
    {
        using var session = new EngineSession(new GameSettings());
        Assert.Contains("lava land", Assert.Throws<InvalidDataException>(() => CavernDefinition.Parse("a", """{ "biomes": ["lava land"] }""")).Message);
        Assert.Contains("stem", Assert.Throws<InvalidDataException>(() => CavernDefinition.Parse("a", """{ "growths": [{ "kind": "mushroom", "block": "core:moss" }] }""")).Message);
        Assert.Contains("long", Assert.Throws<InvalidDataException>(() => CavernDefinition.Parse("a", """{ "growths": [{ "kind": "spike", "block": "core:moss", "maxLength": 99 }] }""")).Message);
        Assert.Single(Cavern.Resolve([CavernDefinition.Parse("a", """{ "floor": "core:moss" }""")], session.BlockRegistry));
        Assert.Empty(Cavern.Resolve([CavernDefinition.Parse("a", """{ "floor": "core:cheese" }""")], session.BlockRegistry));
    }
}
