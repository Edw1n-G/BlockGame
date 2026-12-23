using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Rules;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

/// <summary>Filling and emptying buckets on a stone floor (y 0) under air.</summary>
public class BucketTests : EngineTestBase
{
    private BlockRegistry Registry => Session.BlockRegistry;
    private ushort Water => Registry.GetRoleBlock(BlockRoles.Water);
    private ushort Lava => Registry.GetRoleBlock(BlockRoles.Lava);
    private ushort Empty => Registry.GetBlockId("core:bucket");
    private ushort Full(ushort fluid) => Registry.FilledBucket(Empty, fluid);

    private readonly Inventory _inventory = new();
    private readonly Buckets _buckets;

    public BucketTests()
    {
        AddChunk(new ChunkCoord(0, 0, 0, 0));
        for (int x = 0; x < 16; x++)
        for (int z = 0; z < 16; z++) Session.World.SetBlock(x, 0, z, Stone);
        _buckets = new Buckets(Registry, Session.Rules, Session.World.GetBlockAt);
    }

    private ushort At(int x, int y, int z) => Session.World.GetBlockAt(x, y, z);

    /// <summary>Uses the bucket in the first slot, looking straight down on a column.</summary>
    private (int, int, int)? UseOn(int x, int z)
    {
        var eye = new Vector3D<float>(x + 0.5f, 5, z + 0.5f);
        var down = new Vector3D<float>(0, -1, 0);
        return _buckets.Use(_inventory, 0, Session.Physics.CastRay(eye, down, 8, fluids: true), Session.Physics.CastRay(eye, down, 8));
    }

    [Fact]
    public void ABucketTakesTheFluidAndPoursItOutElsewhere()
    {
        foreach (ushort fluid in new[] { Water, Lava })
        {
            Session.World.SetBlock(5, 1, 5, fluid);
            _inventory.Clear();
            _inventory.Add(Empty);
            Assert.Equal((5, 1, 5), UseOn(5, 5));
            Assert.Equal((0, Full(fluid)), (At(5, 1, 5), _inventory.Slots[0].Item));
            Assert.Equal((9, 1, 9), UseOn(9, 9));
            Assert.Equal((fluid, Empty), (At(9, 1, 9), _inventory.Slots[0].Item));
            Session.World.SetBlock(9, 1, 9, 0);
        }
    }

    [Fact]
    public void OfAStackOneIsFilled_AndNothingHappensWithoutAFluid()
    {
        _inventory.Add(Empty, 3);
        Assert.Null(UseOn(5, 5));
        Session.World.SetBlock(5, 1, 5, Water);
        Assert.NotNull(UseOn(5, 5));
        Assert.Equal((Empty, 2, 1), (_inventory.Slots[0].Item, _inventory.Count(Empty), _inventory.Count(Full(Water))));
    }

    [Fact]
    public void WaterIsNotPouredIntoWater()
    {
        Session.World.SetBlock(5, 1, 5, Water);
        _inventory.Add(Full(Water));
        Assert.Null(UseOn(5, 5));
        Assert.Equal(1, _inventory.Count(Full(Water)));
    }

    [Fact]
    public void LavaBesideWaterTurnsToStone()
    {
        Session.World.SetBlock(5, 1, 5, Water);
        _inventory.Add(Full(Lava));
        Assert.Equal((6, 1, 5), UseOn(6, 5));
        Assert.Equal((Stone, Water, Empty), (At(6, 1, 5), At(5, 1, 5), _inventory.Slots[0].Item));
    }

    [Fact]
    public void OnlyBucketsAreBuckets()
    {
        Assert.True(Registry.IsBucket(Empty) && Registry.IsBucket(Full(Water)) && Registry.IsBucket(Full(Lava)));
        Assert.False(Registry.IsBucket(0) || Registry.IsBucket(Stone) || Registry.IsBucket(Water));
        Assert.False(Registry.CanStand(Empty) || Registry.CanStand(Full(Water)));
        // On the bar, unlike other things that are only carried.
        Assert.True(Registry.CanHold(Empty) && Registry.CanHold(Full(Lava)) && Registry.CanHold(Stone));
        Assert.False(Registry.CanHold(Registry.GetBlockId("core:iron_ingot")));
    }
}
