using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class FogSettingsTests
{
    [Fact]
    public void FogEndsJustInsideTheRenderDistance()
    {
        Assert.Equal(19.5f * 16, Renderer.FogEndFor(20));
        Assert.Equal(16f, Renderer.FogEndFor(0));
        Assert.True(Renderer.FogEndFor(GameSettings.MinimumRenderDistance) * ShaderManager.FogStartFraction > 16);
        Assert.Equal(19.5f * 32, Renderer.Lod1FogEndFor(20));
    }

    [Fact]
    public void FogIsOnByDefaultClonedAndOffForFrameBenchmarks()
    {
        Assert.True(new GameSettings().Fog);
        Assert.False(new GameSettings { Fog = false }.Clone().Fog);
        var options = EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]);
        Assert.False(options.Settings().Fog);
        Assert.False(options.Settings().Lod);
    }
}
