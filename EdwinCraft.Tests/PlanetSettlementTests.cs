using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

/// <summary>Villages, outposts and the ways between them on a planet, on a coarse map.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class PlanetSettlementTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private TerrainGenerator Generator => _session.TerrainGenerator;

    public PlanetSettlementTests(PlanetClimateTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private StructureRegion RegionOf(PlanetPlace place)
    {
        var (x, z) = _atlas.Grid.Block(place.Point);
        return Generator.Structures!.InRegion((int)Math.Floor(x / (double)StructurePlacement.RegionSize), (int)Math.Floor(z / (double)StructurePlacement.RegionSize));
    }

    // The top block of what one walks on: ground, or the bridge over water.
    private int FloorAt(int x, int z) => Generator.WaterAt(x, z) is var water and not PlanetWater.None ? water : Generator.GroundAt(x, z);

    [Fact]
    public void PeopleLiveWhereTheMapHasThem()
    {
        var places = _atlas.Places.Where(p => p.Kind <= PlaceKind.Village).ToArray();
        var homes = places.Select(p => RegionOf(p).Residences.Count).ToArray();
        Assert.True(homes.Count(n => n >= VillagePlanner.MinHouses) > 0.8 * places.Length, string.Join(' ', homes));
        // And their paths lead to the road that passes.
        int joined = places.Count(p => RegionOf(p).Path.Keys.Any(c => Generator.OnPath(c.X, c.Z)));
        Assert.True(joined > 0.7 * places.Length, $"{joined} of {places.Length}");
    }

    [Fact]
    public void NoHouseStandsOnARoadOrInWater()
    {
        foreach (var site in _atlas.Places.Where(p => p.Kind <= PlaceKind.Outpost).SelectMany(p => RegionOf(p).Sites).Where(s => s.Structure.Definition.City is null))
            for (int x = site.X; x < site.X + site.SizeX; x++)
            for (int z = site.Z; z < site.Z + site.SizeZ; z++)
            {
                Assert.False(Generator.OnPath(x, z));
                Assert.True(Generator.GroundAt(x, z) >= Generator.WaterAt(x, z));
            }
    }

    [Fact]
    public void EveryOutpostHasAHouseOnLevelGround_AndAWayToOtherPeople()
    {
        var outposts = _atlas.Places.Where(p => p.Kind == PlaceKind.Outpost).ToArray();
        Assert.NotEmpty(outposts);
        foreach (var place in outposts)
        {
            var site = Assert.Single(RegionOf(place).Sites);
            Assert.True(site.Structure.Definition.Outpost);
            Assert.Contains(_atlas.Roads, r => r.Points[0] == place.Point || r.Points[^1] == place.Point);
        }
    }

    [Fact]
    public void VillagesAreJoinedToTheOtherPeople()
    {
        var beside = _atlas.Roads.SelectMany(r => r.Points.Zip(r.Points.Skip(1))).SelectMany(p => new[] { p, (p.Second, p.First) }).ToLookup(p => p.Item1, p => p.Item2);
        int alone = 0;
        foreach (var village in _atlas.Places.Where(p => p.Kind == PlaceKind.Village))
        {
            var seen = new HashSet<int> { village.Point };
            var open = new Queue<int>(seen);
            while (open.TryDequeue(out int point))
                foreach (int next in beside[point]) if (seen.Add(next)) open.Enqueue(next);
            if (!_atlas.Places.Any(p => p.Kind is PlaceKind.City or PlaceKind.Town && seen.Contains(p.Point))) alone++;
        }
        Assert.True(alone <= 0.1 * _atlas.Places.Count(p => p.Kind == PlaceKind.Village), alone.ToString());
    }

    [Fact]
    public void RoadsArePaved_AndRarelyNeedAJump()
    {
        ushort paving = _session.BlockRegistry.GetRoleBlock(BlockRoles.Path), planks = _session.BlockRegistry.GetRoleBlock(BlockRoles.Bridge);
        int columns = 0, high = 0, bridges = 0;
        var places = _atlas.Roads.SelectMany(r => r.Points).Where(p => p % 7 == 0)
            .Concat(_atlas.Roads.SelectMany(r => r.Points).Where(_atlas.IsRiver).Take(40)).Distinct();
        foreach (int point in places)
        {
            var at = PlanetStrips.Swung(_atlas.Grid, _atlas.Seed, PlanetStrips.Middle(_atlas.Grid, point));
            int x = WorldWrap.Block((int)MathF.Floor(at.X)), z = WorldWrap.Block((int)MathF.Floor(at.Y));
            for (int i = -8; i < 8; i++)
            {
                if (!Generator.OnPath(x + i, z)) continue;
                // In a city they have its pavement, and its wall may stand on them.
                if (Generator.Structures!.InRegion((x + i) >> 7, z >> 7).Paving != 0) continue;
                int floor = FloorAt(x + i, z);
                bool bridge = Generator.WaterAt(x + i, z) != PlanetWater.None;
                ushort block = Generator.GenerateChunk(ChunkData.WorldToChunkCoord(x + i, floor, z)).GetBlock((x + i) & 15, floor & 15, z & 15);
                Assert.True((bridge ? planks : paving) == block, $"{x+i} {floor} {z} bridge {bridge} block {block} lake {_atlas.IsLake(point)} map {_atlas.HeightAt(point)} level {_atlas.LevelAt(point)} ground {Generator.GroundAt(x + i, z)} water {Generator.WaterAt(x + i, z)} rims {string.Join(' ', _atlas.Relief.Rims.Select(r => r.Line.Across(x, z)))}");
                columns++;
                if (bridge) bridges++;
                if (Generator.OnPath(x + i + 1, z) && Math.Abs(FloorAt(x + i + 1, z) - floor) > 1) high++;
            }
        }
        Assert.True(columns > 500 && bridges > 10, $"{columns} {bridges}");
        Assert.True(high < 0.03 * columns, $"{high} of {columns}");
    }

    [Fact]
    public void RoadsBesideTheSeaStayDry()
    {
        ushort paving = _session.BlockRegistry.GetRoleBlock(BlockRoles.Path);
        int columns = 0;
        foreach (int point in _atlas.Roads.SelectMany(r => r.Points).Distinct().Where(p => _atlas.HeightAt(p) < 6 && !_atlas.IsRiver(p) && Enumerable.Range(0, 8).Any(d => _atlas.IsSea(_atlas.Grid.Next(p, d)))))
        {
            var at = PlanetStrips.Swung(_atlas.Grid, _atlas.Seed, PlanetStrips.Middle(_atlas.Grid, point));
            // On this coarse map a bend passes its point at some distance.
            for (int i = -16; i < 16; i++)
            {
                int x = WorldWrap.Block((int)MathF.Floor(at.X) + i), z = WorldWrap.Block((int)MathF.Floor(at.Y) + i);
                if (!Generator.OnPath(x, z) || Generator.WaterAt(x, z) != PlanetWater.None) continue; // Bridges cross rivers.
                int ground = Generator.GroundAt(x, z);
                Assert.True(ground > TerrainGenerator.SeaLevel, $"{x} {z} lies at {ground}, map {_atlas.HeightAt(point)}, rims {string.Join(' ', _atlas.Relief.Rims.Select(r => r.Line.Across(x, z) + "/" + r.Line.FromGate(x, z)))}");
                Assert.Equal(paving, Generator.GenerateChunk(ChunkData.WorldToChunkCoord(x, ground, z)).GetBlock(x & 15, ground & 15, z & 15));
                columns++;
            }
        }
        Assert.True(columns > 30, columns.ToString());
    }

    [Fact]
    public void NoEarthHangsOverABuilding()
    {
        foreach (var site in _atlas.Places.Where(p => p.Kind <= PlaceKind.Village).SelectMany(p => RegionOf(p).Sites))
        {
            var structure = site.Structure.Definition;
            if (site.MaxY <= site.FloorY + structure.SizeY - 1) continue;
            // Above a low building the ground is gone as high as it may have been.
            for (int x = 0; x < site.SizeX; x++)
            for (int z = 0; z < site.SizeZ; z++)
            for (int y = structure.SizeY; y <= site.MaxY - site.FloorY; y++)
            {
                var chunk = ChunkData.WorldToChunkCoord(WorldWrap.Block(site.X + x), site.FloorY + y, WorldWrap.Block(site.Z + z));
                Assert.Equal(0, Generator.GenerateChunk(chunk).Blocks?[ChunkData.ToIndex((site.X + x) & 15, (site.FloorY + y) & 15, (site.Z + z) & 15)] ?? 0);
            }
        }
    }

    [Fact]
    public void NoTreeGrowsOnARoad()
    {
        var generator = new VegetationGenerator(Generator, TreeSpecies.LoadAll());
        int plants = 0;
        foreach (int point in _atlas.Roads.SelectMany(r => r.Points).Where(p => p % 97 == 0).Take(20))
        {
            var (x, z) = _atlas.Grid.Block(point);
            foreach (var plant in generator.Generate(VegetationTile.Of(x, Generator.GroundAt(x, z), z)))
            {
                Assert.False(Generator.OnPath(plant.X, plant.Z), $"{plant.X} {plant.Z}");
                plants++;
            }
        }
        Assert.True(plants > 50, plants.ToString());
    }

    [Fact]
    public void PlayersStartInAVillageButNotInAHouse()
    {
        var (x, y, z) = Generator.StartOn(_atlas);
        Assert.False(Generator.Structures!.IsBuilt(x, y + 1, z));
        Assert.Contains(Generator.Structures.ResidencesNear(new(x, y, z), 100), _ => true);
    }

    [Fact]
    public void WithoutHousesThereAreNoRoads()
    {
        using var empty = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Structures = false, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
        foreach (int point in _atlas.Roads.SelectMany(r => r.Points).Take(200))
        {
            var at = PlanetStrips.Swung(_atlas.Grid, _atlas.Seed, PlanetStrips.Middle(_atlas.Grid, point));
            Assert.False(empty.TerrainGenerator.OnPath((int)at.X, (int)at.Y, 3));
        }
    }
}
