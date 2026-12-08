using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class SprintFovTests
{
    [Fact]
    public void SprintingWidensTheViewGraduallyAndReleasingNarrowsIt()
    {
        float blend = 0;
        blend = Renderer.EaseSprintFov(blend, sprinting: true, 1 / 60f);
        Assert.InRange(blend, 0.1f, 0.2f);
        for (int i = 0; i < 120; i++) blend = Renderer.EaseSprintFov(blend, true, 1 / 60f);
        Assert.InRange(blend, 0.99f, 1f);
        for (int i = 0; i < 120; i++) blend = Renderer.EaseSprintFov(blend, false, 1 / 60f);
        Assert.InRange(blend, 0f, 0.01f);
    }

    [Fact]
    public void ALongFrameNeverOvershoots()
    {
        Assert.Equal(1f, Renderer.EaseSprintFov(0, true, 5f));
        Assert.Equal(0f, Renderer.EaseSprintFov(1, false, 5f));
    }
}
