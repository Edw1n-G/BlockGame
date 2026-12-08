using EdwinCraft.Audio;

namespace EdwinCraft.Tests;

public class SoundSynthTests
{
    [Fact]
    public void BreakAndPlaceAreShortAudibleAndFadeOut()
    {
        foreach (var samples in new[] { SoundSynth.Break(0.3f, 1), SoundSynth.Place(1) })
        {
            Assert.InRange(samples.Length, SoundSynth.SampleRate / 20, SoundSynth.SampleRate / 4);
            Assert.True(samples.Max(s => Math.Abs((int)s)) > short.MaxValue / 10, "audible");
            Assert.True(Math.Abs((int)samples[0]) < 2000, "no click at the start");
            Assert.True(samples[^50..].All(s => Math.Abs((int)s) < short.MaxValue / 20), "fades out");
        }
    }

    [Fact]
    public void StoneSoundsBrighterThanLeaves()
    {
        // Mean absolute sample-to-sample change rises with high-frequency content.
        static double Roughness(short[] s) => Enumerable.Range(1, s.Length - 1).Average(i => Math.Abs(s[i] - s[i - 1]));
        double stone = Roughness(SoundSynth.Break(SoundSynth.BrightnessFor("core:stone"), 7));
        double leaves = Roughness(SoundSynth.Break(SoundSynth.BrightnessFor("core:tree_leaves"), 7));
        Assert.True(stone > leaves * 1.5, $"stone {stone}, leaves {leaves}");
    }

    [Fact]
    public void SoundsAreDeterministicPerSeed() =>
        Assert.Equal(SoundSynth.Break(0.5f, 3), SoundSynth.Break(0.5f, 3));

    [Fact]
    public void SplashIsLongerThanABreakAndFadesOut()
    {
        var splash = SoundSynth.Splash(1);
        Assert.True(splash.Length > SoundSynth.Break(0.3f, 1).Length);
        Assert.True(splash.Max(s => Math.Abs((int)s)) > short.MaxValue / 10, "audible");
        Assert.True(Math.Abs((int)splash[0]) < 2000, "no click at the start");
        Assert.True(splash[^50..].All(s => Math.Abs((int)s) < short.MaxValue / 20), "fades out");
    }

    [Fact]
    public void RainLoopsWithoutAJumpAtTheSeam()
    {
        var rain = SoundSynth.RainLoop(1);
        Assert.Equal(SoundSynth.SampleRate * 2, rain.Length);
        int typicalStep = (int)Enumerable.Range(1, rain.Length - 1).Average(i => Math.Abs(rain[i] - rain[i - 1]));
        Assert.True(Math.Abs(rain[0] - rain[^1]) < typicalStep * 6, $"seam {rain[0] - rain[^1]}, typical step {typicalStep}");
        Assert.True(rain.Max(s => Math.Abs((int)s)) > short.MaxValue / 20, "audible");
    }

    [Theory]
    [InlineData(1f, 50f, true, false, 1f)]
    [InlineData(1f, 120f, true, false, 0.25f)]  // snow is quiet
    [InlineData(1f, 50f, false, false, 0f)]     // sounds off
    [InlineData(1f, 50f, true, true, 0f)]       // under water
    [InlineData(0f, 50f, true, false, 0f)]      // dry weather
    public void RainLoudnessFollowsWeatherAndPlace(float intensity, float eyeY, bool soundOn, bool underWater, float expected) =>
        Assert.Equal(expected, EdwinCraft.States.Game.RainLoudness(intensity, new System.Numerics.Vector3(0, eyeY, 0), soundOn, underWater));

    [Fact]
    public void CricketLoopIsMostlyQuietWithChirps()
    {
        var crickets = SoundSynth.CricketLoop(1);
        Assert.Equal(SoundSynth.SampleRate * 4, crickets.Length);
        Assert.True(crickets.Max(s => Math.Abs((int)s)) > short.MaxValue / 8, "audible chirps");
        Assert.True(crickets.Count(s => s == 0) > crickets.Length / 2, "silence between chirps");
        Assert.Equal(0, crickets[0]);
        Assert.Equal(0, crickets[^1]);
    }

    [Theory]
    [InlineData(1f, 0f, true, false, 0f)]           // day
    [InlineData(0.25f, 0f, true, false, 1f)]        // midnight
    [InlineData(0.25f, 1f, true, false, 0f)]        // heavy rain
    [InlineData(0.25f, 0f, false, false, 0f)]       // sounds off
    [InlineData(0.25f, 0f, true, true, 0f)]         // below sea level
    public void CricketsSingAtNightOutdoorsWhenDry(float daylight, float rain, bool soundOn, bool below, float expected) =>
        Assert.Equal(expected, EdwinCraft.States.Game.CricketLoudness(daylight, rain, soundOn, below), 3);
}
