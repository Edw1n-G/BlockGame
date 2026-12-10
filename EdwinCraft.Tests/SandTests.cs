using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Tests;

public class SandTests
{
    [Theory]
    [InlineData(-7, false)]
    [InlineData(-6, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void BeachesSpanShallowsAndTheShoreline(int y, bool beach) => Assert.Equal(beach, TerrainGenerator.IsBeach(y));

    [Fact]
    public void SandIsTheSandRoleAndFalls()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.True(registry.TryGetBlockId("core:sand", out ushort sand));
        Assert.Equal(sand, registry.GetRoleBlock(EdwinCraft.Core.Blocks.BlockRoles.Sand));
        Assert.True(registry.Falls(sand));
        Assert.False(registry.Falls(registry.GetBlockId("core:stone")));
    }
}
