using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using System.Numerics;

namespace EdwinCraft.Tests;

public class BlockRulesTests : EngineTestBase
{
    private ushort Role(string role) => Session.BlockRegistry.GetRoleBlock(role);

    public BlockRulesTests() => AddChunk(new ChunkCoord(0, 0, 0, 0));

    [Fact]
    public void BreakingLeavesAirAndReturnsTheBlock()
    {
        PlaceBlock(4, 4, 4, Stone);
        Assert.Equal(Stone, Session.Rules.Break(4, 4, 4));
        Assert.Equal(0, Session.World.GetBlockAt(4, 4, 4));
        Assert.Equal(0, Session.Rules.Break(4, 4, 4));
    }

    [Fact]
    public void BreakingUnderSandLetsItFall()
    {
        ushort sand = Role(BlockRoles.Sand);
        PlaceBlock(4, 1, 4, Stone);
        PlaceBlock(4, 2, 4, Stone);
        PlaceBlock(4, 3, 4, sand);
        Session.Rules.Break(4, 2, 4);
        Assert.Equal(sand, Session.World.GetBlockAt(4, 2, 4));
        Assert.Equal(0, Session.World.GetBlockAt(4, 3, 4));
    }

    [Fact]
    public void PlacedSandDropsUntilSupported()
    {
        ushort sand = Role(BlockRoles.Sand);
        PlaceBlock(4, 1, 4, Stone);
        Session.Rules.Place(4, 8, 4, sand);
        Assert.Equal(sand, Session.World.GetBlockAt(4, 2, 4));
        Assert.Equal(0, Session.World.GetBlockAt(4, 8, 4));
    }

    [Fact]
    public void OpaqueBlocksTurnGrassBelowIntoDirtTransparentOnesDoNot()
    {
        ushort grass = Role(BlockRoles.Grass), dirt = Role(BlockRoles.Dirt), leaves = Role(BlockRoles.Leaves);
        PlaceBlock(4, 4, 4, grass);
        Session.Rules.Place(4, 5, 4, leaves);
        Assert.Equal(grass, Session.World.GetBlockAt(4, 4, 4));
        Session.Rules.Break(4, 5, 4);
        Session.Rules.Place(4, 5, 4, Stone);
        Assert.Equal(dirt, Session.World.GetBlockAt(4, 4, 4));
    }

    [Fact]
    public void FluidsAreNotCollectable()
    {
        Assert.True(Session.Rules.IsCollectable(Stone));
        Assert.False(Session.Rules.IsCollectable(Role(BlockRoles.Water)));
        Assert.False(Session.Rules.IsCollectable(0));
    }

    [Fact]
    public void TickGrowsGrassOverBareDirtNextToGrass()
    {
        ushort grass = Role(BlockRoles.Grass), dirt = Role(BlockRoles.Dirt);
        for (int x = 0; x < 16; x++)
        for (int z = 0; z < 16; z++)
            PlaceBlock(x, 4, z, x < 8 ? grass : dirt);
        int grown = 0;
        for (int i = 0; i < 200; i++) grown += Session.Rules.Tick(1, new Vector3(8, 4, 8));
        Assert.True(grown > 0);
        Assert.Equal(grass, Session.World.GetBlockAt(8, 4, 8));
    }
}
