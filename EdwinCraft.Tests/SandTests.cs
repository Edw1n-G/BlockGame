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
    public void SandIsRegisteredWithoutShiftingTheStoneTextureLayer()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.True(registry.TryGetBlockId("core:sand", out ushort sand));
        // The sand texture is named so it sorts after stone: the mesh golden fixtures store stone's texture layer.
        ushort stoneLayer = registry.Get(registry.GetBlockId("core:stone"), 0);
        Assert.True(registry.Get(sand, 0) > stoneLayer);
    }
}
