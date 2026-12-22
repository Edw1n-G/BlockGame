using EdwinCraft.Core.Common;
using Xunit;

namespace EdwinCraft.Tests;

public class FallingBlocksTests
{
    private const ushort Stone = 1, Sand = 2, Water = 3;
    private readonly Dictionary<(int, int, int), ushort> _blocks = new();

    private ushort Get(int x, int y, int z) => _blocks.GetValueOrDefault((x, y, z));
    private void Set(int x, int y, int z, ushort id) { if (id == 0) _blocks.Remove((x, y, z)); else _blocks[(x, y, z)] = id; }
    private int Settle(int y) => FallingBlocks.Settle(0, y, 0, (x, by, z) => by < _loadedFrom ? null : Get(x, by, z), Set, id => id == Sand, id => id == Water);
    private int _loadedFrom = int.MinValue;

    // A pool four blocks deep with its surface at y 4.
    private void Pool()
    {
        for (int x = -1; x <= 1; x++)
        for (int z = -1; z <= 1; z++)
        for (int y = 0; y <= 4; y++) Set(x, y, z, y == 0 ? Stone : Water);
    }

    [Fact]
    public void SandSinksToTheBottomOfTheWater()
    {
        Pool();
        Set(0, 8, 0, Sand);
        Set(0, 9, 0, Sand);
        Assert.Equal(2, Settle(8));
        Assert.Equal(Sand, Get(0, 1, 0));
        Assert.Equal(Sand, Get(0, 2, 0));
        Assert.Equal(Water, Get(0, 3, 0));
        Assert.Equal(Water, Get(0, 4, 0));
        for (int y = 5; y < 10; y++) Assert.Equal(0, Get(0, y, 0));
    }

    [Fact]
    public void SandLetGoUnderWaterLeavesNoHole_AndOnTheSurfaceNoBump()
    {
        Pool();
        Set(0, 3, 0, Sand);
        Assert.Equal(1, Settle(3));
        Assert.Equal(Sand, Get(0, 1, 0));
        Assert.Equal(Water, Get(0, 3, 0));
        Set(0, 5, 0, Sand);
        Assert.Equal(1, Settle(5));
        Assert.Equal(Sand, Get(0, 2, 0));
        Assert.Equal(0, Get(0, 5, 0));
    }

    [Fact]
    public void SandDoesNotFallOutOfTheLoadedWorld()
    {
        _loadedFrom = 0;
        Set(0, 5, 0, Sand);
        Assert.Equal(0, Settle(5));
        Assert.Equal(Sand, Get(0, 5, 0));
        Set(0, 0, 0, Stone);
        Assert.Equal(1, Settle(5));
        Assert.Equal(Sand, Get(0, 1, 0));
    }

    [Fact]
    public void SandDropsOntoTheGround()
    {
        Set(0, 0, 0, Stone);
        Set(0, 5, 0, Sand);
        Assert.Equal(1, Settle(5));
        Assert.Equal(Sand, Get(0, 1, 0));
        Assert.Equal(0, Get(0, 5, 0));
    }

    [Fact]
    public void AStackFallsTogetherAndStopsAtNonFallingBlocks()
    {
        Set(0, 0, 0, Stone);
        Set(0, 3, 0, Sand);
        Set(0, 4, 0, Sand);
        Set(0, 5, 0, Stone);
        Set(0, 6, 0, Sand);
        Assert.Equal(2, Settle(3));
        Assert.Equal(Sand, Get(0, 1, 0));
        Assert.Equal(Sand, Get(0, 2, 0));
        Assert.Equal(Stone, Get(0, 5, 0));
        Assert.Equal(Sand, Get(0, 6, 0));
    }

    [Fact]
    public void SupportedOrNonFallingBlocksStay()
    {
        Set(0, 0, 0, Stone);
        Set(0, 1, 0, Sand);
        Set(0, 4, 0, Stone);
        Assert.Equal(0, Settle(1));
        Assert.Equal(0, Settle(4));
        Assert.Equal(Stone, Get(0, 4, 0));
    }

    [Fact]
    public void ADeepFallEndsOnTheGroundAndNotInMidAir()
    {
        Set(0, 0, 0, Stone);
        Set(0, FallingBlocks.MaxFall + 1, 0, Sand);
        Assert.Equal(1, Settle(FallingBlocks.MaxFall + 1));
        Assert.Equal(Sand, Get(0, 1, 0));
    }

    [Fact]
    public void OverTheVoidABlockStaysWhereItIs()
    {
        Set(0, 100, 0, Sand);
        Assert.Equal(0, Settle(100));
        Assert.Equal(Sand, Get(0, 100, 0));
    }
}
