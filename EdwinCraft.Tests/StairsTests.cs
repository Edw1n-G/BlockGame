using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

public sealed class StairsTests : IDisposable
{
    private static readonly ChunkCoord Origin = new(0, 0, 0, 0);
    private readonly EngineSession _session = new(new GameSettings());
    private readonly ushort _stone;
    private readonly Stairs _stairs;
    private readonly BlockRules _rules;

    public StairsTests()
    {
        var registry = _session.BlockRegistry;
        _stone = registry.GetRoleBlock(BlockRoles.Stone);
        _stairs = registry.StairsOf(registry.GetBlockId("core:stone_stairs"))!.Value;
        _rules = new BlockRules(_session.World, registry);
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++) blocks[ChunkData.ToIndex(x, 0, z)] = _stone;
        _session.ChunkProvider.Chunkdata[Origin] = new ChunkData(Origin, blocks);
    }

    private ushort PlusX => _stairs.First;
    private void Set(int x, int y, int z, ushort block) => _session.World.SetBlock(x, y, z, block);

    private BlockResult Ray(Vector3 from, Vector3 to) =>
        _session.Raycaster.CastBlockRay(new(from.X, from.Y, from.Z), new Vector3D<float>(to.X - from.X, to.Y - from.Y, to.Z - from.Z), 10);

    [Fact]
    public void StairsLeadUpWhereThePlayerLooks()
    {
        var registry = _session.BlockRegistry;
        Assert.Equal(registry.GetBlockId("core:stone_stairs"), _stairs.Item);
        var floor = Ray(new(8.5f, 4, 8.5f), new(8.5f, 0, 8.5f));
        foreach (var (look, shape) in new[]
                 {
                     (new Vector3(1, -2, 0.5f), BlockShape.StairsPlusX), (new Vector3(-1, 0, 0.5f), BlockShape.StairsMinusX),
                     (new Vector3(0.1f, 0, 1), BlockShape.StairsPlusZ), (new Vector3(0, 0, -1), BlockShape.StairsMinusZ)
                 })
        {
            var placed = _rules.PlacementAt(floor, _stairs.Item, look)!.Value;
            Assert.Equal((8, 1, 8), (placed.X, placed.Y, placed.Z));
            Assert.Equal(shape, registry.ShapeOf(placed.Block));
            Assert.Equal(_stairs.Item, _rules.ItemOf(placed.Block));
        }
    }

    [Fact]
    public void TheRayMeetsTreadAndRiser()
    {
        Set(8, 1, 8, PlusX);
        var tread = Ray(new(8.2f, 4, 8.5f), new(8.2f, 0, 8.5f));
        Assert.Equal((new Vector3D<int>(0, 1, 0), 0.5f), (tread.HitNormal, tread.HitHeight));
        Assert.Equal(1f, Ray(new(8.8f, 4, 8.5f), new(8.8f, 0, 8.5f)).HitHeight);
        var riser = Ray(new(4, 1.75f, 8.5f), new(12, 1.75f, 8.5f));
        Assert.Equal((new Vector3D<int>(8, 1, 8), new Vector3D<int>(-1, 0, 0)), (riser.HitPosition, riser.HitNormal));
        // Past the step, over the tread.
        Assert.False(Ray(new(8.2f, 1.75f, 4), new(8.2f, 1.75f, 12)).Hit);
        Assert.True(Ray(new(8.8f, 1.75f, 4), new(8.8f, 1.75f, 12)).Hit);
    }

    [Fact]
    public void WalkingUpRisesHalfABlockAtATime()
    {
        for (int z = 0; z < 16; z++) { Set(6, 1, z, PlusX); Set(7, 1, z, _stone); Set(7, 2, z, PlusX); Set(8, 2, z, _stone); }
        var body = new PlayerBody(new Vector3(4.5f, 1, 8.5f), _session.World.IsSolidForMovement, _session.World.IsFluid, shapeAt: _session.World.ShapeAt);
        float last = 1, highest = 1;
        for (int i = 0; i < 60; i++)
        {
            body.Step(1 / 60f, new Vector2(4, 0), false);
            Assert.True(body.Position.Y - last < 0.51f, $"Rose by {body.Position.Y - last}.");
            last = body.Position.Y;
            highest = Math.Max(highest, last);
        }
        Assert.Equal(3, highest, 3);

        // From behind it is a wall of one block, and the side over the tread is open.
        Set(12, 1, 8, PlusX);
        body = new PlayerBody(new Vector3(12.2f, 4, 8.5f), _session.World.IsSolidForMovement, _session.World.IsFluid, halfWidth: 0.15f, shapeAt: _session.World.ShapeAt);
        for (int i = 0; i < 90; i++) body.Step(1 / 60f, default, false);
        Assert.Equal(1.5f, body.Position.Y, 3);
    }

    // Faces above the floor: (x, z, face, box).
    private List<(int X, int Z, int Face, int Box)> Faces()
    {
        using var mesher = new Lod0Mesher(Origin, _session.ChunkProvider.GetChunkData(Origin)!, _session.ChunkProvider, _session.BlockRegistry);
        var words = mesher.CpuFaces;
        var faces = new List<(int, int, int, int)>();
        for (int i = 0; i < words.Length; i += 2)
            if (((words[i] >> 4) & 15) == 1)
                faces.Add(((int)words[i] & 15, (int)(words[i] >> 8) & 15, (int)(words[i] >> 12) & 7, (int)(words[i + 1] >> 12) & 7));
        return faces;
    }

    [Fact]
    public void TheMeshHasBothBoxesWithoutHiddenSides()
    {
        Set(8, 1, 8, PlusX);
        // Lower half: top and four sides (it lies on the floor). Step: top, front, back and two sides, no underside.
        Assert.Equal(10, Faces().Count);
        Assert.DoesNotContain((8, 8, 1, 3), Faces());

        // Side by side the touching sides go; behind each other the step's back shows over the next one's tread.
        Set(8, 1, 9, PlusX);
        Assert.Equal(20 - 4, Faces().Count);
        Set(8, 1, 9, 0);
        Set(9, 1, 8, PlusX);
        var faces = Faces();
        Assert.Contains((8, 8, 5, 3), faces);
        Assert.DoesNotContain((8, 8, 5, 1), faces);
        Assert.DoesNotContain((9, 8, 4, 1), faces);

        // Stone hides the back, both boxes of it, but keeps its own side, which the front of the tread leaves open.
        Set(9, 1, 8, _stone);
        faces = Faces();
        Assert.DoesNotContain(faces, f => f is (8, 8, 5, _));
        Assert.Contains((9, 8, 4, 0), faces);
    }

    public void Dispose() => _session.Dispose();
}
