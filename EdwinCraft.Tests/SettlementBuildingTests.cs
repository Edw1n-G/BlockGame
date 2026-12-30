using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Societies;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Tests;

/// <summary>What settlements build gets a place in the world, goes up in stages, spares what players built, and is saved.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class SettlementBuildingTests : IClassFixture<PlanetClimateTests.Planet>, IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("buildings");
    private readonly PlanetAtlas _atlas;
    private readonly List<EngineSession> _sessions = [];
    private readonly World _world;

    public SettlementBuildingTests(PlanetClimateTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _world = NewWorld();
    }

    public void Dispose()
    {
        foreach (var session in _sessions) session.Dispose();
        WorldWrap.Disable();
        _folder.Delete(recursive: true);
    }

    // The same planet, as if the game had been started again.
    private World NewWorld(Func<StructureSite, bool>? leaves = null)
    {
        var session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance,
            settings: new GameSettings { Seed = _atlas.Seed, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
        _sessions.Add(session);
        return new World(session, _atlas, leaves ?? (_ => true));
    }

    private sealed class World
    {
        private readonly Queue<IJob> _jobs = new();
        private readonly JobContext _context;
        public TerrainGenerator Terrain { get; }
        public BlockRegistry Registry { get; }
        public StructurePlacement Structures => Terrain.Structures!;
        public SocietyRules Rules { get; }
        public IReadOnlyList<Settlement> All { get; }
        public SettlementBuildings Buildings { get; }

        public World(EngineSession session, PlanetAtlas atlas, Func<StructureSite, bool> leaves)
        {
            (Terrain, Registry) = (session.TerrainGenerator, session.BlockRegistry);
            Rules = SocietyRules.Load(Registry)!;
            All = new SocietyFounding(atlas, Rules).Found();
            var rounds = new SocietyRounds(Rules, All, 0, _ => true);
            Buildings = new(rounds, Structures, Terrain, leaves, job => { _jobs.Enqueue(job); return true; });
            _context = new(null!, null!, Registry);
        }

        public Settlement Village => All.First(place => place.Kind == PlaceKind.Village && Region(place).Residences.Count >= 4 && Region(place).Path.Count > 0);

        public StructureRegion Region(Settlement place) => Structures.InRegion(StructurePlacement.Region(WorldWrap.Block(place.X)), StructurePlacement.Region(WorldWrap.Block(place.Z)));

        public int Kind(string building) => Rules.BuildingAt(building);

        // Until everything has its place.
        public List<OwnBuilding> Look()
        {
            var changed = new List<OwnBuilding>();
            Buildings.Update();
            do
            {
                while (_jobs.TryDequeue(out var job)) job.Execute(_context);
                Buildings.Update();
            } while (_jobs.Count > 0);
            while (Buildings.TryTakeChanged(out var building)) changed.Add(building);
            return changed;
        }

        // As if a round had passed.
        public List<OwnBuilding> LookAgain()
        {
            typeof(SettlementBuildings).GetField("_seen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(Buildings, -1);
            return Look();
        }
    }

    private static bool Overlap(StructureSite a, StructureSite b) => a.Meets(b.X, int.MinValue, b.Z, b.X + b.SizeX - 1, int.MaxValue, b.Z + b.SizeZ - 1);

    [Fact]
    public void WhatALedgerHasMoreThanOnTheFirstDayStandsInTheWorld()
    {
        var place = _world.Village;
        int before = _world.Region(place).Sites.Length, homes = _world.Structures.ResidencesNear(new(place.X, _world.Region(place).Sites[0].FloorY, place.Z), 200).Count();
        place.Ledger.Built[_world.Kind("house")] += 2;
        place.Ledger.Built[_world.Kind("store")] += 1;
        var built = _world.Look();
        Assert.Equal(3, built.Count);
        Assert.Equal(before, _world.Region(place).Sites.Count(site => !built.Exists(own => own.Site == site)));
        Assert.Equal(homes + 2, _world.Structures.ResidencesNear(new(place.X, built[0].Site.FloorY, place.Z), 200).Count());
        foreach (var own in built)
        {
            var site = own.Site;
            Assert.Single(_world.Structures.InRegion(site.X >> 7, site.Z >> 7).Sites, site);
            Assert.DoesNotContain(_world.Structures.InRegion(site.X >> 7, site.Z >> 7).Sites, other => other != site && Overlap(site, other));
            Assert.NotEmpty(own.Path);
            // Chunks made from now on hold it.
            int x = site.X + site.SizeX / 2, z = site.Z + site.SizeZ / 2;
            Assert.Equal(site.At(site.SizeX / 2, 0, site.SizeZ / 2), BlockAt(_world.Terrain, x, site.FloorY, z));
        }
        Assert.Empty(_world.LookAgain());
    }

    private static ushort BlockAt(TerrainGenerator terrain, int x, int y, int z) =>
        terrain.GenerateChunk(new ChunkCoord(x >> 4, y >> 4, z >> 4, 0)).GetBlock(x & 15, y & 15, z & 15);

    [Fact]
    public void TheSameLedgersGiveTheSamePlaces()
    {
        var other = NewWorld();
        foreach (var world in new[] { _world, other })
            foreach (var place in world.All) place.Ledger.Built[world.Kind("house")] += 1;
        _world.Look();
        other.Look();
        Assert.True(_world.All.Count(place => _world.Buildings.Of(place.Index).Count > 0) > 0.8 * _world.All.Count);
        foreach (var place in _world.All)
            Assert.Equal(_world.Buildings.Of(place.Index).Select(own => (own.Site.X, own.Site.FloorY, own.Site.Z, own.Site.Turns)),
                other.Buildings.Of(place.Index).Select(own => (own.Site.X, own.Site.FloorY, own.Site.Z, own.Site.Turns)));
    }

    [Fact]
    public void AHouseGoesUpInStagesAndIsLivedInOnlyWhenItIsDone()
    {
        var place = _world.Village;
        int house = _world.Kind("house");
        float effort = _world.Rules.Buildings[house].Effort;
        (place.Ledger.Project, place.Ledger.WorkLeft) = (house, effort);
        var begun = Assert.Single(_world.Look()).Site;
        Assert.Equal(1, begun.Layers);
        Assert.Null(begun.Residence);
        Assert.Equal(0, begun.At(begun.SizeX / 2, 2, begun.SizeZ / 2));
        int last = 1;
        foreach (float left in new[] { 0.6f, 0.2f })
        {
            place.Ledger.WorkLeft = effort * left;
            var now = Assert.Single(_world.LookAgain()).Site;
            Assert.Equal((begun.X, begun.Z, begun.Turns), (now.X, now.Z, now.Turns));
            Assert.InRange(now.Layers, last + 1, now.Structure.Definition.SizeY - 1);
            last = now.Layers;
        }
        place.Ledger.Project = -1;
        place.Ledger.Built[house]++;
        var done = Assert.Single(_world.LookAgain()).Site;
        Assert.True(done.IsComplete);
        Assert.NotNull(done.Residence);
        Assert.Single(_world.Buildings.Of(place.Index));
    }

    [Fact]
    public void ABetterFieldTakesThePlaceOfTheOldOne()
    {
        var place = _world.Village;
        int field = _world.Kind("field"), watered = _world.Kind("watered_field");
        place.Ledger.Built[field]++;
        var old = Assert.Single(_world.Look()).Site;
        place.Ledger.Built[field]--;
        place.Ledger.Built[watered]++;
        var better = Assert.Single(_world.LookAgain());
        Assert.Equal((watered, old.X, old.Z, "watered_field"), (better.Kind, better.Site.X, better.Site.Z, better.Site.Structure.Definition.Name));
        Assert.Single(_world.Buildings.Of(place.Index));
    }

    [Fact]
    public void WhereAPlayerLivesNothingIsBuilt()
    {
        var spared = new List<StructureSite>();
        var world = NewWorld(site => { spared.Add(site); return false; });
        world.Village.Ledger.Built[world.Kind("house")]++;
        Assert.Empty(world.Look());
        Assert.NotEmpty(spared);
    }

    [Fact]
    public void WhatWasBuiltAndSeenIsSaved()
    {
        var place = _world.Village;
        place.Ledger.Built[_world.Kind("house")]++;
        place.Ledger.Built[_world.Kind("workshop")]++;
        (place.Ledger.Project, place.Ledger.WorkLeft) = (_world.Kind("store"), 1);
        _world.Look();
        var visits = new Visits(_world.Rules);
        visits.See(place.Index, place.Look(_world.Rules));
        string file = Path.Combine(_folder.FullName, BuildingStore.FileName);
        BuildingStore.Save(file, _world.Rules, _world.Buildings, visits);

        var again = NewWorld();
        var seen = new Visits(again.Rules);
        BuildingStore.Load(file, again.Rules, again.Structures.Structures, again.Buildings, seen);
        var own = _world.Buildings.Of(place.Index);
        Assert.Equal(3, own.Count);
        Assert.Equal(own.Select(o => (o.Kind, o.Site.X, o.Site.FloorY, o.Site.Z, o.Site.Layers, o.Site.Seed, o.Path.Count)),
            again.Buildings.Of(place.Index).Select(o => (o.Kind, o.Site.X, o.Site.FloorY, o.Site.Z, o.Site.Layers, o.Site.Seed, o.Path.Count)));
        Assert.Equal(_world.Region(place).Path.Count, again.Region(place).Path.Count);
        Assert.Equal(visits.Last[place.Index].Built, seen.Last[place.Index].Built);
        File.WriteAllBytes(file, [1, 2, 3]);
        Assert.Throws<InvalidDataException>(() => BuildingStore.Load(file, again.Rules, again.Structures.Structures, again.Buildings, seen));
    }

    [Fact]
    public void WhoComesBackHearsWhatHappened()
    {
        var place = _world.Village;
        var visits = new Visits(_world.Rules);
        Assert.Null(visits.See(place.Index, place.Look(_world.Rules)));
        place.Round += 3;
        Assert.Null(visits.See(place.Index, place.Look(_world.Rules)));
        place.Round += 48;
        place.Ledger.People += 4;
        place.Ledger.Built[_world.Kind("house")] += 2;
        var news = visits.See(place.Index, place.Look(_world.Rules))!;
        Assert.Equal((48, 4, -1, false), (news.Rounds, news.People, news.Tools, news.Hungered));
        Assert.Equal((_world.Kind("house"), 2), Assert.Single(news.Built));
        Assert.Null(visits.See(place.Index, place.Look(_world.Rules)));
    }

    // ---- what players built ----

    private sealed class Edits(TerrainGenerator terrain) : IEditedTerrain
    {
        private readonly Dictionary<ChunkCoord, ChunkData> _chunks = [];

        public void Set(int x, int y, int z, ushort block)
        {
            var coord = new ChunkCoord(x >> 4, y >> 4, z >> 4, 0);
            if (!_chunks.TryGetValue(coord, out var chunk)) _chunks[coord] = chunk = terrain.GenerateChunk(coord);
            chunk.SetBlock(x & 15, y & 15, z & 15, block);
        }

        public ChunkData? Edited(ChunkCoord coord) => _chunks.GetValueOrDefault(coord);
        public bool AnyWithin(ChunkCoord node) => false;
    }

    private bool Leaves(Action<Edits, StructureSite, Func<string, ushort>> build)
    {
        // Where a house would stand if nobody had been there.
        var world = NewWorld();
        world.Village.Ledger.Built[world.Kind("house")]++;
        var site = Assert.Single(world.Look()).Site;
        var edits = new Edits(_world.Terrain);
        build(edits, site, name => _world.Registry.GetBlockId(name));
        return new PlayerCamps(edits, _world.Terrain, _world.Registry).Leaves(site);
    }

    [Theory]
    [InlineData("core:dirt", 60, true)]
    [InlineData("core:snow", 60, true)]
    [InlineData("core:tree_log", 60, true)]
    [InlineData("core:bricks", 20, true)]
    [InlineData("core:bricks", 30, false)]
    [InlineData("core:chest", 1, false)]
    [InlineData("core:workbench", 1, false)]
    [InlineData("core:bed", 1, false)]
    public void HeapsAndSmallBuildsMayBeBuiltOverButNoCamp(string block, int count, bool may) => Assert.Equal(may, Leaves((edits, site, id) =>
    {
        for (int i = 0; i < count; i++) edits.Set(site.X + i % 6, site.GroundY + 6 + i / 36, site.Z + i / 6 % 6, id(block));
    }));

    [Theory]
    [InlineData(5, false)]
    [InlineData(12, true)]
    public void TheGroundAroundACampBelongsToIt(int away, bool may) =>
        Assert.Equal(may, Leaves((edits, site, id) => edits.Set(site.X - away, site.GroundY + 2, site.Z, id("core:chest"))));

    [Fact]
    public void WhatIsJoinedToACampBelongsToIt() => Assert.False(Leaves((edits, site, id) =>
    {
        // A fence of logs from a chest far enough away into the place.
        for (int i = -11; i < 2; i++) edits.Set(site.X + i, site.GroundY + 7, site.Z + 1, id("core:tree_log"));
        edits.Set(site.X - 12, site.GroundY + 7, site.Z + 1, id("core:chest"));
    }));

    // ---- chunks that exist already ----

    [Fact]
    public void ChunksThatExistGetTheBuildingToo()
    {
        using var store = new ChunkStore(_folder.FullName, _world.Registry);
        using var chunks = new ChunkProvider(NullChunkGpuMeshFactory.Instance) { Store = store };
        var spot = NewWorld();
        spot.Village.Ledger.Built[spot.Kind("house")] += 6;
        // One that lies in several chunks.
        var own = spot.Look().First(o => o.Site.X >> 4 != (o.Site.X + o.Site.SizeX - 1) >> 4 && o.Site.Z >> 4 != (o.Site.Z + o.Site.SizeZ - 1) >> 4);
        var site = own.Site;
        var touched = new List<ChunkCoord>();
        for (int x = site.X >> 4; x <= (site.X + site.SizeX - 1) >> 4; x++)
        for (int y = site.MinY >> 4; y <= site.MaxY >> 4; y++)
        for (int z = site.Z >> 4; z <= (site.Z + site.SizeZ - 1) >> 4; z++) touched.Add(new(x, y, z, 0));
        // One was saved, one is on its way, the rest is loaded.
        long late = 0;
        for (int i = 0; i < touched.Count; i++)
        {
            var chunk = _world.Terrain.GenerateChunk(touched[i]);
            if (i == 0) store.Save(chunk);
            else
            {
                long request = chunks.BeginChunkRequest(touched[i])!.Value;
                if (i == 1) late = request;
                else Assert.True(chunks.TryPublishChunkData(touched[i], request, chunk));
            }
        }
        var changes = new StructureChanges(chunks, _world.Registry, _world.Structures.PathBlock, block => _world.Registry.HasTag(block, "tag:dirt"));
        changes.Add(site, own.Path);
        for (int i = 0; i < 50; i++) changes.Tick(_ => true);
        Assert.True(changes.Waiting >= touched.Count);
        for (int i = 0; i < 50; i++) changes.Tick(_ => false);
        Assert.Equal(1, changes.Waiting);
        Assert.True(chunks.TryPublishChunkData(touched[1], late, _world.Terrain.GenerateChunk(touched[1])));
        changes.Finish();
        Assert.Equal(0, changes.Waiting);
        foreach (var coord in touched)
        {
            var now = chunks.Edited(coord);
            var expected = spot.Terrain.GenerateChunk(coord);
            for (int cell = 0; cell < ChunkData.BlockCount; cell++)
            {
                var (x, y, z) = (cell >> 8, cell >> 4 & 15, cell & 15);
                var (wx, wy, wz) = (coord.X * 16 + x, coord.Y * 16 + y, coord.Z * 16 + z);
                // Beside the walls the ground stays as it was, with its half steps.
                if (!site.Meets(wx, wy, wz, wx, wy, wz) || site.At(wx - site.X, 0, wz - site.Z) < 0) continue;
                Assert.True(expected.GetBlock(x, y, z) == (now ?? _world.Terrain.GenerateChunk(coord)).GetBlock(x, y, z),
                    $"{wx - site.X},{wy - site.FloorY},{wz - site.Z} in chunk {touched.IndexOf(coord)}: {expected.GetBlock(x, y, z)} and {now?.GetBlock(x, y, z)}");
            }
        }
    }
}
