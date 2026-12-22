using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

public sealed class DoorTests : IDisposable
{
    private readonly EngineSession _session = new(new GameSettings());
    private readonly ushort _door, _open, _stone;
    private readonly BlockRules _rules;

    public DoorTests()
    {
        _door = _session.BlockRegistry.GetBlockId("core:door");
        _open = _session.BlockRegistry.GetBlockId("core:door_open");
        _stone = _session.BlockRegistry.GetRoleBlock(BlockRoles.Stone);
        _rules = new BlockRules(_session.World, _session.BlockRegistry);
        // A wall along X at z = 8 with a gap of one block at x = 8.
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++)
            for (int y = 0; y < 5; y++)
                if (x != 8 || y is 0 or > 2) blocks[ChunkData.ToIndex(x, y, 8)] = _stone;
        _session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = new ChunkData(new ChunkCoord(0, 0, 0, 0), blocks);
    }

    private ushort At(int x, int y, int z) => _session.World.GetBlockAt(x, y, z);

    [Fact]
    public void ADoorIsPlacedUsedAndBrokenAsAWhole()
    {
        var changes = new List<(int, int, int, ushort)>();
        _rules.Changed += (x, y, z, id) => changes.Add((x, y, z, id));
        Assert.True(_rules.Fits(8, 1, 8, _door));
        Assert.False(_rules.Fits(8, 2, 8, _door)); // The wall goes on above.
        _rules.Place(8, 1, 8, _door);
        Assert.Equal((_door, _door, _stone), (At(8, 1, 8), At(8, 2, 8), At(8, 3, 8)));
        Assert.True(_session.World.IsSolidForMovement(8, 1, 8));

        Assert.True(_rules.UseDoor(8, 2, 8));
        Assert.Equal((_open, _open), (At(8, 1, 8), At(8, 2, 8)));
        Assert.False(_session.World.IsSolidForMovement(8, 1, 8) || _session.World.IsSolidForMovement(8, 2, 8));
        Assert.Equal(_door, _rules.ItemOf(_open));
        Assert.True(_rules.UseDoor(8, 1, 8));
        Assert.Equal(_door, At(8, 2, 8));
        Assert.False(_rules.UseDoor(7, 1, 8));

        _rules.Break(8, 2, 8);
        Assert.Equal((0, 0, _stone), (At(8, 1, 8), At(8, 2, 8), At(8, 3, 8)));
        Assert.Equal(8, changes.Count); // A server hears of both halves every time.
    }

    [Fact]
    public void TheLeafClosesTheGap_AndTwoDoorsOpenFromTheMiddle()
    {
        _rules.Place(8, 1, 8, _door);
        var single = _rules.DoorAt(8, 2, 8)!.Value;
        Assert.Equal(new Door(8, 1, 8, 2, AlongX: true, HingeHigh: false, Open: false), single);

        _rules.Break(9, 1, 8);
        _rules.Break(9, 2, 8);
        _rules.Place(9, 1, 8, _door);
        Assert.False(_rules.DoorAt(8, 1, 8)!.Value.HingeHigh);
        Assert.True(_rules.DoorAt(9, 1, 8)!.Value.HingeHigh);

        // The end of the leaf, away from the hinge: across the gap when closed, into the room when open.
        foreach (var door in new[] { single, single with { HingeHigh = true }, single with { AlongX = false }, single with { AlongX = false, HingeHigh = true } })
        {
            Vector3 End(float swing) => door.Hinge + Vector3.Transform(Vector3.UnitX, Matrix4x4.CreateRotationY(door.Angle(swing)));
            float across = door.HingeHigh ? 0 : 1;
            AssertNear(door.AlongX ? new(8 + across, 1, 8.5f) : new(8.5f, 1, 8 + across), End(0));
            AssertNear(door.Hinge + (door.AlongX ? Vector3.UnitZ : Vector3.UnitX), End(1));
        }

        static void AssertNear(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{expected} {actual}");
    }

    [Fact]
    public void TheCrosshairPassesAnOpenDoor()
    {
        _rules.Place(8, 1, 8, _door);
        BlockResultOf(new(8.5f, 1.5f, 4), out bool closed);
        _rules.UseDoor(8, 1, 8);
        BlockResultOf(new(8.5f, 1.5f, 4), out bool open);
        Assert.True(closed);
        Assert.False(open);
        // Along the side the open leaf stands at, it can still be aimed at.
        var hit = _session.Physics.CastRay(new(8.6f, 1.5f, 5f), new(-0.6f + 0.02f, 0, 3.8f), 8);
        Assert.True(hit.Hit);

        void BlockResultOf(Vector3D<float> from, out bool hits) => hits = _session.Physics.CastRay(from, new(0, 0, 1), 8).Hit;
    }

    [Fact]
    public void ChunksShowTheWallBehindADoor_ButNoCubeInItsPlace()
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        long Faces() { using var mesher = new Lod0Mesher(coord, _session.ChunkProvider.GetChunkData(coord)!, _session.ChunkProvider, _session.BlockRegistry); return mesher.Groups.Start(FaceGroups.Count); }
        long gap = Faces();
        _rules.Place(8, 1, 8, _door);
        Assert.Equal(gap, Faces());
    }

    [Fact]
    public void LeavesSwing_AndOpenForPeopleWithoutChangingTheBlock()
    {
        _rules.Place(8, 1, 8, _door);
        var swings = new DoorSwings(_session.World, _session.BlockRegistry);
        float Swing(params Vector3[] people)
        {
            for (int i = 0; i < 60; i++) swings.Update(1 / 60f, new Vector3(8, 2, 4), people);
            return Assert.Single(swings.Doors).Swing;
        }
        Assert.Equal(0, Swing());
        Assert.Equal(1, Swing(new Vector3(8.5f, 1, 7.6f)));
        Assert.Equal(_door, At(8, 1, 8));
        Assert.Equal(0, Swing(new Vector3(8.5f, 1, 2)));
        _rules.UseDoor(8, 1, 8);
        swings.Refresh();
        swings.Update(0.1f, new Vector3(8, 2, 4), []);
        Assert.InRange(Assert.Single(swings.Doors).Swing, 0.2f, 0.5f);
        _rules.Break(8, 1, 8);
        swings.Refresh();
        swings.Update(0.1f, new Vector3(8, 2, 4), []);
        Assert.Empty(swings.Doors);
    }

    public void Dispose() => _session.Dispose();
}
