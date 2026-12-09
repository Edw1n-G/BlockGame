using EdwinCraft.Audio;

namespace EdwinCraft.Tests;

public class MusicTests
{
    private sealed class FixedRandom(double value) : Random
    {
        public override double NextDouble() => value;
    }

    [Fact]
    public void FirstTrackStartsAfterTheFirstDelayAndOnlyOnce()
    {
        var schedule = new MusicSchedule(new FixedRandom(0)); // shortest delays
        int starts = 0;
        float time = 0;
        for (; time < MusicSchedule.FirstDelayMin - 0.5f; time += 0.1f)
            if (schedule.Update(0.1f, 150)) starts++;
        Assert.Equal(0, starts);
        for (; time < MusicSchedule.FirstDelayMin + 150; time += 0.1f)
            if (schedule.Update(0.1f, 150)) starts++;
        Assert.Equal(1, starts);
    }

    [Fact]
    public void TracksAreSeparatedByALongGap()
    {
        var schedule = new MusicSchedule(new FixedRandom(0));
        var startTimes = new List<float>();
        for (float time = 0; time < 1200; time += 0.25f)
            if (schedule.Update(0.25f, 150)) startTimes.Add(time);
        Assert.True(startTimes.Count >= 2);
        Assert.InRange(startTimes[1] - startTimes[0], 150 + MusicSchedule.GapMin - 1, 150 + MusicSchedule.GapMax + 1);
    }

    [Fact]
    public void StoppingWaitsAFullGapBeforeTheNextTrack()
    {
        var schedule = new MusicSchedule(new FixedRandom(0));
        while (!schedule.Update(1, 150)) { }
        Assert.True(schedule.Playing);
        schedule.Stop();
        Assert.False(schedule.Playing);
        for (float t = 0; t < MusicSchedule.GapMin - 2; t++) Assert.False(schedule.Update(1, 150));
    }

    [Fact]
    public void EmbeddedTrackDecodes()
    {
        var music = SoundLibrary.LoadMusic(SoundLibrary.AmbientMusic);
        Assert.NotNull(music);
        Assert.Equal(2, music!.Channels);
        Assert.InRange(music.Seconds, 120, 180);
        Assert.Contains(music.Samples.Take(music.SampleRate * 60), s => Math.Abs((int)s) > 3000); // not silent
    }
}
