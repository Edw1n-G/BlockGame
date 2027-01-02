using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Labyrinths;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Planet.Deep;

namespace EdwinCraft.Tests;

/// <summary>The world far below a planet, the boss sea above it and the way from one to the other, in generated blocks.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class DeepWorldTests : IClassFixture<PlanetGroundTests.Planet>, IDisposable
{
    private const int Around = PlanetBuilder.DefaultPeriod / 16;
    private readonly PlanetAtlas _atlas;
    private readonly EngineSession _session;
    private TerrainGenerator Generator => _session.TerrainGenerator;
    private DeepMap Map => Generator.Deep!.Map;
    private ushort Closed => _session.BlockRegistry.GetRoleBlock(BlockRoles.ClosedRock);
    private ushort Water => _session.BlockRegistry.GetRoleBlock(BlockRoles.Water);

    public DeepWorldTests(PlanetGroundTests.Planet planet)
    {
        WorldWrap.Configure(PlanetStore.MapSize);
        _atlas = planet.Atlas;
        _session = new(new EngineContext(NullChunkGpuMeshFactory.Instance, settings: new GameSettings { Seed = 7, PlanetMap = true, Worldtype = GameSettings.PlanetWorldtype }, planet: _atlas));
    }

    public void Dispose()
    {
        _session.Dispose();
        WorldWrap.Disable();
    }

    private static int Short(int c) => (c % Around + Around + Around / 2) % Around - Around / 2;

    // The generated blocks by place, also beyond the border of the map. For one thread.
    private Func<int, int, int, ushort> Blocks()
    {
        var chunks = new Dictionary<(int, int, int), ChunkData>();
        return (x, y, z) =>
        {
            var at = (x >> 4, y >> 4, z >> 4);
            if (!chunks.TryGetValue(at, out var chunk)) chunks[at] = chunk = Generator.GenerateChunk(new ChunkCoord(Short(x >> 4), y >> 4, Short(z >> 4), 0));
            return chunk.GetBlock(x & 15, y & 15, z & 15);
        };
    }

    private static (int X, int Y, int Z) Whole(Vector3 at) => ((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z));

    // Everywhere one gets from the shore of the sea by walking, falling and swimming, down to the ground of the deep.
    private HashSet<(int X, int Y, int Z)> FromTheShore(Func<int, int, int, bool> free, bool climbs)
    {
        var block = Blocks();
        bool Free(int x, int y, int z) => free(x, y, z) && !_session.BlockRegistry.IsSolid(block(x, y, z));
        bool Wet(int x, int y, int z) => block(x, y, z) == Water;
        var from = Map.Sea - 118 * Map.Outwards;
        var start = Whole(new Vector3(from.X, DeepMap.Shore + 1, from.Y));
        var seen = new HashSet<(int X, int Y, int Z)> { start };
        var open = new Queue<(int X, int Y, int Z)>(seen);
        while (open.TryDequeue(out var at))
        {
            var (x, y, z) = at;
            bool stands = climbs || !Free(x, y - 1, z) || Wet(x, y, z);
            if (!stands) { Visit(x, y - 1, z); continue; }
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                Visit(x + dx, y, z + dz);
                if (Free(x, y + 2, z)) Visit(x + dx, y + 1, z + dz);
            }
            Visit(x, y - 1, z);
            if (climbs || Wet(x, y, z)) Visit(x, y + 1, z);
        }
        return seen;

        void Visit(int x, int y, int z)
        {
            if (Vector2.Distance(new(x, z), Map.Sea) > 175 || y < DeepMap.Foot - 30 || y < DeepMap.Plate && Vector2.Distance(new(x, z), Map.Sea) > 115) return;
            if (!seen.Contains((x, y, z)) && Free(x, y, z) && Free(x, y + 1, z) && seen.Add((x, y, z))) open.Enqueue((x, y, z));
        }
    }

    [Fact]
    public void OneSwimsToTheGate_AndWalksDownTheStairs()
    {
        var seen = FromTheShore((_, _, _) => true, climbs: false);
        Assert.Contains(seen, s => s.Y < DeepMap.Foot + 20 && Vector2.Distance(new(s.X, s.Z), Map.Sea) > 100);
        // And back up again, from the foot of the stairs: no step is higher than one block.
        var block = Blocks();
        var steps = seen.Where(s => s.Y < DeepMap.Shore - 2 && Vector2.Distance(new(s.X, s.Z), Map.Sea) < 24 && _session.BlockRegistry.IsSolid(block(s.X, s.Y - 1, s.Z))).ToHashSet();
        for (int y = DeepMap.Foot; y < DeepMap.Shore - 2; y++) Assert.Contains(steps, s => s.Y == y);
    }

    [Fact]
    public void AClosedGateIsTheEndOfTheWay()
    {
        var (middle, through, width, height) = Map.Gate;
        var beside = new Vector2(-through.Y, through.X);
        bool IsGate(int x, int y, int z)
        {
            var at = new Vector2(x + 0.5f, z + 0.5f) - new Vector2(middle.X, middle.Z);
            return MathF.Abs(Vector2.Dot(at, through)) < 1 && MathF.Abs(Vector2.Dot(at, beside)) < width / 2f + 1 && y >= middle.Y && y < middle.Y + height;
        }
        // Even for someone who could fly.
        var seen = FromTheShore((x, y, z) => !IsGate(x, y, z), climbs: true);
        Assert.Contains(seen, s => Vector2.Distance(new(s.X, s.Z), Map.Sea) < DeepMap.Core);
        Assert.DoesNotContain(seen, s => s.Y < DeepMap.Plate);
        // The island around the stairs is of rock that no tool breaks.
        var block = Blocks();
        for (int y = DeepMap.Shore + 3; y > DeepMap.PlateBottom; y -= 7)
            for (int i = 0; i < 12; i++)
            {
                var at = Map.Sea + 27 * new Vector2(MathF.Cos(i * MathF.Tau / 12), MathF.Sin(i * MathF.Tau / 12));
                if (MathF.Abs(Vector2.Dot(at - Map.Sea, beside)) > 5) Assert.Equal(Closed, block((int)at.X, y, (int)at.Y));
            }
    }

    [Fact]
    public void ClosedRockLiesOverIt_ButForTheWays()
    {
        var ways = Generator.Labyrinths!.Sites.Where(s => s.Labyrinth.Definition.Place == LabyrinthPlace.DeepWorld).ToArray();
        Assert.NotEmpty(ways);
        Parallel.For(0, 900, i =>
        {
            int cx = (int)(Map.Middle.X / 16) + (i % 30 - 15) * 11, cz = (int)(Map.Middle.Y / 16) + (i / 30 - 15) * 11;
            if (Generator.Deep!.Map.From(Map.Sea, cx * 16, cz * 16).Length() < 60 || ways.Any(w => w.Meets(cx * 16, -500, cz * 16, cx * 16 + 15, 0, cz * 16 + 15))) return;
            foreach (int cy in new[] { DeepMap.Plate / 16 - 1, DeepMap.Plate / 16 - 2, DeepMap.Bottom / 16 })
                Assert.Equal(-1, Generator.GenerateChunk(new ChunkCoord(Short(cx), cy, Short(cz), 0)).Blocks.AsSpan().IndexOfAnyExcept(Closed));
        });
        Assert.Equal(DeepMap.Bottom, _session.Rules.LowestY);
    }

    [Fact]
    public void RiversBeginWhereWaterFallsFromTheCeiling_AndStayInTheirBeds()
    {
        var falls = Map.Falls.ToArray();
        Assert.InRange(falls.Length, 8, 24);
        foreach (var (at, level) in falls)
        {
            var column = Map.At(at.X, at.Y);
            Assert.True(column.Falls);
            Assert.Equal(level, column.Water);
            var block = Blocks();
            for (int y = level - 1; y < (int)column.Ceiling - 6; y++) Assert.True(Water == block((int)MathF.Floor(at.X), y, (int)MathF.Floor(at.Y)), $"{at} {y} {level} {column} {_session.BlockRegistry.GetBlockName(block((int)MathF.Floor(at.X), y, (int)MathF.Floor(at.Y)))}");
        }
        int river = 0;
        for (int x = -1900; x < 1900; x += 3)
        for (int z = -1900; z < 1900; z += 3)
        {
            var here = Map.At(Map.Middle.X + x, Map.Middle.Y + z);
            if (!here.IsOpen || here.Water is PlanetWater.None or DeepMap.Lakes) continue;
            river++;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var beside = Map.At(Map.Middle.X + x + dx, Map.Middle.Y + z + dz);
                // The same water, lower water it runs into, or a bank.
                Assert.True(beside.Water != PlanetWater.None || beside.Floor >= here.Water - 0.5f, $"water stands open beside {x} {z}");
            }
        }
        Assert.True(river > 3000, $"{river} places of rivers");
    }

    [Fact]
    public void EveryLevelShowsTheHollow()
    {
        for (int level = 1; level <= 3; level++)
        {
            int size = 16 << level, shown = 0;
            for (int i = 0; i < 40; i++)
            {
                int x = (int)MathF.Floor((Map.Middle.X + 90 * (i % 8 - 4)) / size), z = (int)MathF.Floor((Map.Middle.Y + 90 * (i / 8 - 2)) / size);
                var chunk = Generator.GenerateChunk(new ChunkCoord(WorldWrap.Chunk(x, level), -640 / size, WorldWrap.Chunk(z, level), (byte)level), allSolid: null);
                Assert.False(chunk.IsUniform);
                if (chunk.Blocks is null || chunk.Blocks.Contains((ushort)0)) shown++;
            }
            Assert.True(shown > 25, $"level {level}: {shown}");
        }
    }

    [Theory]
    [InlineData(100f, DeepSide.Above), InlineData(DeepMap.Shore, DeepSide.Above), InlineData(-400f, DeepSide.Both), InlineData(-600f, DeepSide.Below)]
    public void OnlyTheSideOfTheViewerIsMade(float y, DeepSide expected)
    {
        var side = DeepSides.Of(y, DeepSide.Both);
        Assert.Equal(expected, side);
        var (above, below) = (new ChunkCoord(0, 0, 0, 2), new ChunkCoord(0, -10, 0, 2));
        Assert.Equal(side == DeepSide.Below, side.Hides(above));
        Assert.Equal(side == DeepSide.Above, side.Hides(below));
        if (side == DeepSide.Both) return;
        var hidden = side == DeepSide.Above ? below : above;
        var chunk = Generator.GenerateChunk(hidden, side: side);
        Assert.True(chunk.IsUniform && chunk.Blocks is null);
        Assert.True(DeepSides.Changes(hidden, side, DeepSide.Both));
        // A node around both shows the deep world to those below alone.
        Assert.True(DeepSides.Changes(new ChunkCoord(0, -1, 0, 6), DeepSide.Above, DeepSide.Below));
    }

    [Fact]
    public void FarTerrainFollowsTheViewerThroughTheRock()
    {
        var settings = _session.Settings;
        var streamer = new LodStreamer(_session.ChunkProvider, settings, hasDeep: true);
        var provider = _session.ChunkProvider;
        var root = new ChunkCoord(0, -1, 0, (byte)streamer.Tree.Top);
        streamer.Update(new Vector3(0, 90, 0), [new LodRequest(root, false, 1)]);
        Assert.Equal(DeepSide.Above, provider.Side);
        streamer.Update(new Vector3(0, -600, 0), []);
        Assert.Equal(DeepSide.Below, provider.Side);
        Assert.Equal(1, streamer.NodeCount);
        Assert.Equal(1, streamer.PendingCount);
    }
}
