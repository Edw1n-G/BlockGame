using System.Numerics;
using EdwinCraft.Audio;

namespace EdwinCraft.Tests;

public class FootstepsTests
{
    private static int Steps(Footsteps steps, IEnumerable<(Vector3 Feet, bool Ground)> frames) =>
        frames.Count(f => steps.Advance(f.Feet, f.Ground));

    [Fact]
    public void WalkingTenBlocksGivesAStepEveryStride()
    {
        var frames = Enumerable.Range(0, 101).Select(i => (new Vector3(i * 0.1f, 64, 0), true));
        // Half a stride before the first step, then one per stride: 10 blocks -> 5 steps.
        Assert.Equal(5, Steps(new Footsteps(), frames));
    }

    [Fact]
    public void NoStepsInTheAirOrStandingStillOrWhenTeleported()
    {
        var steps = new Footsteps();
        Assert.Equal(0, Steps(steps, Enumerable.Range(0, 100).Select(i => (new Vector3(i * 0.1f, 70, 0), false))));
        Assert.Equal(0, Steps(steps, Enumerable.Range(0, 100).Select(_ => (new Vector3(5, 64, 0), true))));
        Assert.False(steps.Advance(new Vector3(500, 64, 0), true));
    }

    [Fact]
    public void FallingVerticallyIsNotWalking()
    {
        var steps = new Footsteps();
        Assert.Equal(0, Steps(steps, Enumerable.Range(0, 100).Select(i => (new Vector3(0, 64 - i * 0.1f, 0), true))));
    }

    [Fact]
    public void StepSoundIsShortAndQuieterThanABreak()
    {
        var step = SoundSynth.Step(0.3f, 1);
        Assert.True(step.Length < SoundSynth.Break(0.3f, 1).Length);
        Assert.True(step.Max(s => Math.Abs((int)s)) > 1000, "audible");
        Assert.True(Math.Abs((int)step[0]) < 2000, "no click at the start");
    }
}
