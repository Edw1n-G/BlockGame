using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics;
using EdwinCraft.Textures;

namespace EdwinCraft.Tests;

public class HdrTests
{
    [Fact]
    public void ShownColorsBecomeLinearLight()
    {
        Assert.Equal(Vector3.Zero, HdrPostProcess.ToLinear(Vector3.Zero));
        Assert.Equal(Vector3.One, HdrPostProcess.ToLinear(Vector3.One));
        // Half as bright on the screen is about a fifth of the light (the sRGB curve).
        Assert.Equal(0.2140f, HdrPostProcess.ToLinear(new(0.5f)).X, 0.0001f);
        Assert.Equal(0.04f / 12.92f, HdrPostProcess.ToLinear(new(0.04f)).Y, 0.00001f);
    }

    [Fact]
    public void OnlyTexturesOfBlocksThatGiveLightGlow()
    {
        var registry = new BlockRegistry();
        registry.InitializeHeadless();
        var glow = registry.LayerGlow();
        Assert.Equal(registry.TexturePaths.Count, glow.Length);
        Assert.InRange(glow.Count(g => g > 0), 3, glow.Length / 4);
        for (int i = 0; i < glow.Length; i++)
        {
            string name = Path.GetFileNameWithoutExtension(registry.TexturePaths[i]);
            if (name is "lava" or "iron_lamp") Assert.Equal(1, glow[i]);
            else if (name == "yellow_lantern") Assert.Equal(14 / 15f, glow[i]);
            // The cold furnace has the same top as the burning one.
            else if (name is "stone" or "dirt" or "furnace_side" or "furnace_top") Assert.Equal(0, glow[i]);
        }
    }

    [Fact]
    public void TheDarkFrameOfALampDoesNotGlow()
    {
        byte[] texels = [250, 220, 130, 255, 70, 70, 80, 255];
        Assert.Equal([255, 0], TextureArray.GlowOf(texels, 1));
        Assert.Equal([128, 0], TextureArray.GlowOf(texels, 0.5f));
        Assert.Equal([0, 0], TextureArray.GlowOf(texels, 0));
    }

    [Fact]
    public void GlowIsOnByDefaultAndSaved()
    {
        Assert.True(new GameSettings().Glow);
        var loaded = new GameSettings();
        UserSettings.From(new GameSettings { Glow = false }).ApplyTo(loaded);
        Assert.False(loaded.Glow);
    }
}
