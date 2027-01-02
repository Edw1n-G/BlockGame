using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Labyrinths;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Planet.Deep;

namespace EdwinCraft.Tests;

/// <summary>Shortcuts below the rims and dungeons, in generated blocks on a coarse map.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class LabyrinthTests : IClassFixture<PlanetGroundTests.Planet>, IDisposable
{
    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private TerrainGenerator Generator => _session.TerrainGenerator;
    private IReadOnlyList<LabyrinthSite> Sites => Generator.Labyrinths!.Sites;

    public LabyrinthTests(PlanetGroundTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = Session(_atlas);
    }

    private static EngineSession Session(PlanetAtlas? atlas) => new(new EngineContext(NullChunkGpuMeshFactory.Instance,
        settings: new GameSettings { Seed = 7, PlanetMap = atlas != null, Worldtype = atlas != null ? GameSettings.PlanetWorldtype : new GameSettings().Worldtype }, planet: atlas));

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    // The generated blocks by place, also beyond the border of the map. For one thread.
    private Func<int, int, int, ushort> Blocks()
    {
        var chunks = new Dictionary<(int, int, int), ChunkData>();
        const int chunksAround = PlanetBuilder.DefaultPeriod / 16;
        int Short(int c) => (c % chunksAround + chunksAround + chunksAround / 2) % chunksAround - chunksAround / 2;
        return (x, y, z) =>
        {
            var at = (x >> 4, y >> 4, z >> 4);
            if (!chunks.TryGetValue(at, out var chunk)) chunks[at] = chunk = Generator.GenerateChunk(new ChunkCoord(Short(x >> 4), y >> 4, Short(z >> 4), 0));
            return chunk.GetBlock(x & 15, y & 15, z & 15);
        };
    }

    [Fact]
    public void EveryStageHasSome_AndEachLiesWhereItBelongs()
    {
        Assert.Equal(LabyrinthDefinition.Shipped.Count, Labyrinth.Resolve(LabyrinthDefinition.Shipped, _session.BlockRegistry).Count);
        foreach (var kind in LabyrinthDefinition.Shipped)
        {
            var its = Sites.Where(s => s.Labyrinth.Definition == kind).ToArray();
            // Now and then the ground has no way in at the place that was chosen.
            Assert.InRange(its.Length, kind.Place == LabyrinthPlace.DeepWorld ? 1 : kind.HasTwoEnds ? kind.Count : kind.Count - 2, kind.Count);
            foreach (var site in its)
            {
                var (start, far) = (_atlas.StartRim!, _atlas.FarRim!);
                if (kind.IsDescent)
                {
                    var (from, to) = (site.Ways[0].Mouth, site.Ways[1].Mouth);
                    Assert.Equal(kind.Place == LabyrinthPlace.DeepWorld, far.Across(from.X, from.Z) > RimLine.Half + 20);
                    Assert.Equal(kind.Place == LabyrinthPlace.DeepWorld, to.Y < DeepMap.PlateBottom);
                    Assert.True(Generator.Deep!.Map.IsOpen(to.X, to.Y, to.Z));
                    Assert.True(site.Maze.Steps >= 30, "it is no challenge");
                    continue;
                }
                if (kind.IsShortcut)
                {
                    var rim = kind.Place == LabyrinthPlace.StartRim ? start : far;
                    Assert.True(rim.Across(site.Ways[0].Mouth.X, site.Ways[0].Mouth.Z) < -RimLine.Half / 2);
                    Assert.True(rim.Across(site.Ways[1].Mouth.X, site.Ways[1].Mouth.Z) > RimLine.Half);
                    // Nobody gets through by chance.
                    Assert.True(site.Maze.Steps >= 12 && site.Maze.Forks >= 5 && site.Maze.DeadEnds >= 3, $"it is no labyrinth: {site.Maze.Steps} corridors, {site.Maze.Forks} forks, {site.Maze.DeadEnds} dead ends");
                    continue;
                }
                var mouth = Assert.Single(site.Ways).Mouth;
                Assert.NotEmpty(site.Chests);
                Assert.Equal(kind.Place, start.Across(mouth.X, mouth.Z) < 0 ? LabyrinthPlace.StartLand : far.Across(mouth.X, mouth.Z) > 0 ? LabyrinthPlace.FarLands : LabyrinthPlace.MiddleLands);
            }
        }
        var (x, z) = _atlas.Grid.Block(_atlas.Start!.Value);
        Assert.Contains(Sites, s => Vector2.Distance(new(s.Ways[0].Mouth.X, s.Ways[0].Mouth.Z), new(x, z)) < 850);
    }

    [Fact]
    public void OneWalksToEveryRoomAndOutAgain()
    {
        var registry = _session.BlockRegistry;
        Parallel.ForEach(Sites, site =>
        {
            string name = $"{site.Labyrinth.Definition.Name} at {site.Ways[0].Mouth}";
            var block = Blocks();
            bool Free(int x, int y, int z) => !registry.IsSolid(block(x, y, z));
            bool Stands(int x, int y, int z) => (!Free(x, y - 1, z) || registry.IsFluid(block(x, y - 1, z))) && Free(x, y, z) && Free(x, y + 1, z);
            (int X, int Y, int Z) Below(Vector3 p)
            {
                var (x, y, z) = ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z));
                for (int down = -1; down < 7; down++) if (Stands(x, y - down, z)) return (x, y - down, z);
                throw new InvalidOperationException($"{name}: no ground under {p}");
            }
            // In the open beside the mouth, so that the mouth itself is known to be open.
            var mouths = site.Ways.Select(w => Below(w.Mouth)).ToArray();
            var seen = new HashSet<(int X, int Y, int Z)> { mouths[0] };
            var open = new Queue<(int X, int Y, int Z)>(seen);
            while (open.TryDequeue(out var at))
            {
                var (x, y, z) = at;
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    for (int dy = -1; dy <= 1; dy++)
                        if (Stands(x + dx, y + dy, z + dz) && (dy < 1 || Free(x, y + 2, z)) && (dy > -1 || Free(x + dx, y + 1, z + dz))
                            && IsIn(x + dx, y + dy, z + dz) && seen.Add((x + dx, y + dy, z + dz)))
                            open.Enqueue((x + dx, y + dy, z + dz));
            }
            // Only through the labyrinth, and a few steps in front of its mouths.
            bool IsIn(int x, int y, int z) => site.IsOpen(x, y, z) || mouths.Any(m => Math.Abs(m.X - x) <= 14 && Math.Abs(m.Z - z) <= 14 && Math.Abs(m.Y - y) <= 14);

            Assert.All(mouths, m => Assert.True(seen.Contains(m), $"{name}: no way through to {m}"));
            Assert.All(mouths, m => Assert.True(seen.Any(s => Math.Max(Math.Abs(s.X - m.X), Math.Abs(s.Z - m.Z)) is >= 11 and <= 14 && Math.Abs(s.Y - m.Y) <= 14
                && (m == mouths[0] || !site.Labyrinth.Definition.IsDescent ? IsUnderTheSky(s) : Generator.Deep!.Map.IsOpen(s.X, s.Y + 1, s.Z))), $"{name}: the mouth at {m} leads nowhere"));
            foreach (int room in site.Maze.Rooms)
            {
                var (floor, radius, _) = site.Rooms[room];
                Assert.True(seen.Any(s => s.Y == (int)floor.Y && Vector2.Distance(new(s.X + 0.5f, s.Z + 0.5f), new(floor.X, floor.Z)) < radius), $"{name}: no way to the room at {floor}");
            }
            foreach (var (x, y, z) in site.Chests)
            {
                Assert.Equal(_session.BlockRegistry.GetRoleBlock(BlockRoles.Chest), block(x, y, z));
                Assert.Contains(seen, s => Math.Abs(s.X - x) + Math.Abs(s.Z - z) <= 2 && Math.Abs(s.Y - y) <= 1);
                Assert.NotNull(Generator.LootAt((int)_atlas.Islands.Canonical(x), y, (int)_atlas.Islands.Canonical(z), block(x, y, z)));
            }

            bool IsUnderTheSky((int X, int Y, int Z) at) => Enumerable.Range(1, 12).All(up => Free(at.X, at.Y + up, at.Z));
        });
    }

    [Fact]
    public void AShortcutIsOfItsOwn_AndNoCaveLeadsOnFromIt()
    {
        var registry = _session.BlockRegistry;
        Parallel.ForEach(Sites.Where(s => s.Labyrinth.Definition.IsShortcut), site =>
        {
            var block = Blocks();
            bool Free(int x, int y, int z) => !registry.IsSolid(block(x, y, z));
            int Ground(int x, int z) => Generator.GroundAt((int)_atlas.Islands.Canonical(x), (int)_atlas.Islands.Canonical(z));
            var start = site.Rooms[site.Maze.Start].Floor;
            var seen = new HashSet<(int X, int Y, int Z)> { ((int)MathF.Floor(start.X), (int)start.Y, (int)MathF.Floor(start.Z)) };
            var open = new Queue<(int X, int Y, int Z)>(seen);
            int inside = 0, beside = 0;
            while (open.TryDequeue(out var at) && beside < 5000)
            {
                var (x, y, z) = at;
                if (!Free(x, y - 1, z)) _ = site.IsOpen(x, y, z) ? inside++ : beside++;
                foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
                {
                    var to = (X: x + dx, Y: y + dy, Z: z + dz);
                    // Not out into the open.
                    if (!seen.Contains(to) && to.Y < Ground(to.X, to.Z) - 3 && Free(to.X, to.Y, to.Z) && seen.Add(to)) open.Enqueue(to);
                }
            }
            Assert.InRange(inside, 2000, 20000);
            Assert.True(beside < 1000, $"{beside} blocks of caves open into the labyrinth at {site.Ways[0].Mouth}");
        });
    }

    [Fact]
    public void NothingElseOpensIntoThem()
    {
        var registry = _session.BlockRegistry;
        ushort hard = registry.GetRoleBlock(BlockRoles.HardRock);
        Parallel.ForEach(Sites, site =>
        {
            var block = Blocks();
            int lowest = (int)site.Rooms.Min(r => r.Floor.Y), highest = (int)site.Rooms.Max(r => r.Floor.Y) + 9, air = 0;
            // Every third slice of those that reach down through hundreds of blocks.
            for (int x = site.Min.X; x <= site.Max.X; x += site.Labyrinth.Definition.IsDescent ? 3 : 1)
            for (int z = site.Min.Z; z <= site.Max.Z; z++)
            for (int y = lowest; y < Math.Max(highest, Math.Min(TerrainGenerator.SeaLevel, site.Max.Y)); y++)
            {
                if (!site.IsOpen(x, y, z)) continue;
                air++;
                foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
                {
                    if (site.IsOpen(x + dx, y + dy, z + dz)) continue;
                    ushort beside = block(x + dx, y + dy, z + dz);
                    // A way may pass a cave above the sea.
                    if (y + 1 >= TerrainGenerator.SeaLevel && !IsMaze(x, y, z) && site.Ways.Any(w => IsNearOpen(w, x, y, z))) continue;
                    // One that leads down ends in the open.
                    if (site.Labyrinth.Definition.IsDescent && Vector3.Distance(new(x, y, z), site.Ways[1].Mouth) < 10) continue;
                    Assert.True(registry.IsSolid(beside), $"{site.Labyrinth.Definition.Name}: a gap beside {x} {y} {z}");
                }
            }
            Assert.True(air > 2000);
            if (!site.Labyrinth.Definition.HasTwoEnds) return;
            // Whoever wants to dig into a shortcut needs good tools: two blocks behind the wall of a room.
            int layer = site.Maze.Shape.Columns * site.Maze.Shape.Rows;
            var room = site.Rooms[site.Maze.Rooms.First(r => !site.Maze.Drops.Contains(r) && !site.Maze.Drops.Contains(r + layer))].Floor;
            Assert.Equal(hard, block((int)room.X, (int)room.Y - 2, (int)room.Z));

            // The last steps, and the first to both sides of them.
            bool IsNearOpen(LabyrinthWay way, int x, int y, int z) => way.Points.Skip(way.Closed - 5).Any(p => Vector3.Distance(p, new(x, y, z)) < 9);
            bool IsMaze(int x, int y, int z) => site.Rooms.Any(r => y >= r.Floor.Y && y < r.Floor.Y + r.Height && Vector2.Distance(new(x, z), new(r.Floor.X, r.Floor.Z)) < r.Radius);
        });
    }

    [Fact]
    public void AnotherSessionFindsTheSame_InAnyOrder()
    {
        using var other = Session(_atlas);
        Assert.Equal(Sites.Select(s => (s.Labyrinth.Definition.Name, s.Min, s.Max)), other.TerrainGenerator.Labyrinths!.Sites.Select(s => (s.Labyrinth.Definition.Name, s.Min, s.Max)));
        var middle = Sites[0].Rooms[Sites[0].Maze.Start].Floor;
        var coords = Enumerable.Range(0, 64).Select(i => new ChunkCoord(((int)_atlas.Islands.Canonical(middle.X) >> 4) + i % 4 - 2, ((int)middle.Y >> 4) + i / 4 % 4 - 2, ((int)_atlas.Islands.Canonical(middle.Z) >> 4) + i / 16 - 2, 0)).ToArray();
        var expected = coords.Select(c => Generator.GenerateChunk(c).Blocks ?? []).ToArray();
        var actual = coords.Reverse().AsParallel().AsOrdered().Select(c => other.TerrainGenerator.GenerateChunk(c).Blocks ?? []).ToArray();
        Array.Reverse(actual);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void WorldsWithoutAPlanetHaveNone()
    {
        using var plain = Session(null);
        Assert.Null(plain.TerrainGenerator.Labyrinths);
    }

    [Theory, InlineData(5, 7, 3), InlineData(3, 3, 1), InlineData(6, 7, 5)]
    public void CorridorsOnlyMeetInRooms(int columns, int rows, int levels)
    {
        var shape = new MazeShape(columns, rows, levels, 1.5f, 0.3f, 0.3f);
        for (int seed = 0; seed < 20; seed++)
        {
            var maze = Maze.Dig(shape, shape.Room(1, 0, levels - 1), shape.Room(1, rows - 1, levels - 1), seed)!;
            Assert.NotNull(maze);
            var steps = maze.StepsFrom(maze.Start);
            foreach (int room in maze.Rooms)
            {
                Assert.True(room == maze.Start || steps[room] > 0);
                // At most one to each side.
                Assert.Equal(maze.Next(room).Count, maze.Next(room).Select(n => n.Direction).Distinct().Count());
                var (column, row, level) = shape.At(room);
                foreach (var (to, _) in maze.Next(room))
                {
                    var (toColumn, toRow, toLevel) = shape.At(to);
                    Assert.Equal(1, Math.Abs(column - toColumn) + Math.Abs(row - toRow));
                    Assert.InRange(Math.Abs(level - toLevel), 0, 1);
                    if (level != toLevel) Assert.DoesNotContain(maze.Next(shape.Room(column, row, toLevel)), n => n.To == shape.Room(toColumn, toRow, level));
                }
            }
            Assert.DoesNotContain(maze.Drops, d => maze.Drops.Contains(d - columns * rows) || !maze.IsDug(d - columns * rows));
        }
    }

    [Theory]
    [InlineData("""{ "columns": 0 }""")]
    [InlineData("""{ "columns": 1, "rows": 1 }""")]
    [InlineData("""{ "growths": [ { "kind": "mushroom", "block": "core:stone" } ] }""")]
    [InlineData("""{ "loot": [ { "block": "core:stone", "count": 0 } ] }""")]
    public void MistakesInAFileAreNamed(string json) => Assert.Contains("Labyrinth x", Assert.Throws<InvalidDataException>(() => LabyrinthDefinition.Parse("x", json)).Message);
}
