using EdwinCraft.Core.Common;
using Xunit;

namespace EdwinCraft.Tests;

public class FallingBlocksTests
{
    private const ushort Stone = 1, Sand = 2;
    private readonly Dictionary<(int, int, int), ushort> _blocks = new();

    private ushort Get(int x, int y, int z) => _blocks.GetValueOrDefault((x, y, z));
    private void Set(int x, int y, int z, ushort id) { if (id == 0) _blocks.Remove((x, y, z)); else _blocks[(x, y, z)] = id; }
    private int Settle(int y) => FallingBlocks.Settle(0, y, 0, Get, Set, id => id == Sand);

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
    public void FallIsCappedOverTheVoid()
    {
        Set(0, 100, 0, Sand);
        Assert.Equal(1, Settle(100));
        Assert.Equal(Sand, Get(0, 100 - FallingBlocks.MaxFall, 0));
    }
}
