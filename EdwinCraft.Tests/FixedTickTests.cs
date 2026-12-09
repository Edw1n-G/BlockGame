using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class FixedTickTests
{
    [Theory]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(240)]
    [InlineData(37)]
    public void TicksPerSecond_DoNotDependOnTheFrameRate(int fps)
    {
        var tick = new FixedTick(20);
        int steps = 0;
        for (int frame = 0; frame < fps * 10; frame++) steps += tick.Advance(1.0 / fps);
        Assert.InRange(steps, 199, 200);
    }

    [Fact]
    public void AfterAHitch_AtMostMaxStepsRun_AndTheBacklogIsDropped()
    {
        var tick = new FixedTick(60, maxStepsPerFrame: 5);
        Assert.Equal(5, tick.Advance(2.0));
        Assert.Equal(0, tick.Advance(0.001));
        Assert.Equal(1, tick.Advance(1.0 / 60));
    }

    [Fact]
    public void Alpha_IsTheElapsedPartOfTheNextTick()
    {
        var tick = new FixedTick(10);
        Assert.Equal(1, tick.Advance(0.125));
        Assert.Equal(0.25, tick.Alpha, 6);
    }
}
