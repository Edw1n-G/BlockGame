using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class TreeBarkTests
{
    [Fact]
    public void EveryBarkIsABlockTextureWithMaterialMaps()
    {
        using var registry = new BlockRegistry();
        registry.InitializeHeadless();
        var barks = TreeRenderer.BarksIn(registry);
        float[] layers = [barks.X, barks.Y, barks.Z];

        Assert.Equal(TreeTextures.BarkLayers, Enum.GetValues<BarkKind>().Length);
        Assert.Equal(layers.Length, layers.Distinct().Count());
        Assert.Equal(registry.Get(registry.GetRoleBlock(BlockRoles.Log), BlockRegistry.Front), layers[(int)BarkKind.Oak]);
        Assert.All(layers, layer => Assert.True(registry.TextureMaps[(int)layer] is { Normal: not null, Height: not null, Specular: not null }));
    }

    [Fact]
    public void LayersBehindTheBarksHaveAPictureEach()
    {
        const int bytes = TreeTextures.Size * TreeTextures.Size * 4;
        byte[] data = TreeTextures.Generate();
        Assert.Equal((TreeTextures.LayerCount - TreeTextures.BarkLayers) * bytes, data.Length);
        for (int i = 0; i < data.Length; i += bytes) Assert.Contains(data.AsSpan(i, bytes).ToArray(), value => value != 0);
    }
}
