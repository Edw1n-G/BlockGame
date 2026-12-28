using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics;
using EdwinCraft.Textures;

namespace EdwinCraft.Tests;

public class BlockMaterialTests
{
    private static byte[] Gray(params byte[] values) => values.SelectMany(v => new byte[] { v, v, v, 255 }).ToArray();

    [Fact]
    public void AnEvenPictureIsFlatAndAsSmoothAsItsBlock()
    {
        byte[] material = TextureArray.MaterialOf(Gray(90, 90, 90, 90), 2, 0.8f, 1);
        for (int i = 0; i < 4; i++) Assert.Equal([128, 128, 204, 255], material[(i * 4)..(i * 4 + 4)]);
    }

    [Fact]
    public void BrightTexelsStandOutAndDarkOnesAreLessSmooth()
    {
        // One bright column in the middle of three: up to it on its left side, down on its right side.
        byte[] material = TextureArray.MaterialOf(Gray(0, 200, 0), 3, 1, 0);
        Assert.True(material[0] > 128);
        Assert.Equal(128, material[4]);
        Assert.True(material[8] < 128);
        Assert.All(new[] { 1, 5, 9 }, i => Assert.Equal(128, material[i]));
        Assert.True(material[2] < material[6]);
    }

    [Fact]
    public void BlockFilesSayWhatIsSmoothAndWhatIsMetal()
    {
        var registry = new BlockRegistry();
        registry.InitializeHeadless();
        var materials = registry.LayerMaterials();
        Assert.Equal((0.72f, 1f), Of("core:iron_block"));
        Assert.Equal((0.95f, 0f), Of("core:water"));
        Assert.Equal((0f, 0f), Of("core:dirt"));
        (float, float) Of(string block) => materials[registry.Get(registry.GetBlockId(block), BlockRegistry.Top)];
    }

    [Fact]
    public void TheSunIsMirroredByDayWithoutRain()
    {
        Assert.Equal(1, SceneLight.SunShineAt(0.5f, 0));
        Assert.Equal(0, SceneLight.SunShineAt(0.5f, 1));
        Assert.Equal(0, SceneLight.SunShineAt(0, 0));
        // Low in the morning it is mirrored before it throws full shadows.
        Assert.True(SceneLight.SunShineAt(0.27f, 0) > SceneLight.ShadeAt(0.27f, 0) / SceneLight.DeepestShade);
    }

    [Fact]
    public void ShineIsOnByDefaultAndSaved()
    {
        Assert.True(new GameSettings().Shine);
        var loaded = new GameSettings();
        UserSettings.From(new GameSettings { Shine = false }).ApplyTo(loaded);
        Assert.False(loaded.Shine);
    }
}
