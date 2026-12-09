using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public class BlockMiningTests
{
    private static readonly (int, int, int) Block = (1, 2, 3);

    [Theory]
    [InlineData(2f, 1.5f)]
    [InlineData(1f, 0.75f)]
    [InlineData(0.2f, 0.15f)]
    [InlineData(0f, BlockMining.MinBreakSeconds)]
    [InlineData(float.NaN, BlockMining.MinBreakSeconds)]
    public void BreakTimeFollowsHardness(float hardness, float seconds)
        => Assert.Equal(seconds, BlockMining.BreakSeconds(hardness), 4);

    [Fact]
    public void HoldingOnTheSameBlockBreaksItAfterItsTime()
    {
        var mining = new BlockMining();
        int frames = 0;
        while (!mining.Update(0.05f, Block, 1f, holding: true)) frames++;
        Assert.InRange(frames + 1, 15, 16); // 0.75 s at 20 updates per second
        Assert.Null(mining.Target);
        Assert.Equal(0, mining.Progress);
    }

    [Fact]
    public void LettingGoOrLookingAwayStartsOver()
    {
        var mining = new BlockMining();
        mining.Update(0.5f, Block, 1f, true);
        Assert.True(mining.Progress > 0.6f);
        mining.Update(0.05f, Block, 1f, holding: false);
        Assert.Equal(0, mining.Progress);

        mining.Update(0.5f, Block, 1f, true);
        mining.Update(0.05f, (1, 2, 4), 1f, true);
        Assert.Equal((1, 2, 4), mining.Target);
        Assert.True(mining.Progress < 0.1f);

        mining.Update(0.05f, null, 1f, true);
        Assert.Null(mining.Target);
    }

    [Fact]
    public void BlockFilesProvideHardness()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.Equal(2f, registry.GetHardness(registry.GetBlockId("core:stone")));
        Assert.Equal(0.2f, registry.GetHardness(registry.GetBlockId("core:tree_leaves")));
        Assert.Equal(0f, registry.GetHardness(0));
        Assert.Equal(0f, registry.GetHardness(60000));
    }
}
