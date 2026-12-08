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
}
