using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class CaveScaresTests
{
    /// <summary>A flat cave at y 0 whose open columns a test chooses.</summary>
    private sealed class Cave(Func<int, int, bool> isOpen, bool lit = false) : ICaveSpace
    {
        public bool CanStand(int x, int y, int z) => y == 0 && isOpen(x, z);
        public bool IsWall(int x, int y, int z) => y is < 0 or > 5 || !isOpen(x, z);
        public bool IsLit(int x, int y, int z) => lit;
    }

    private static readonly Vector3 Ear = new(0.5f, 1.6f, 0.5f);
    private static readonly Cave Hall = new((x, z) => Math.Abs(x) < 40 && Math.Abs(z) < 40);
    // A corridor that turns a corner 8 blocks ahead.
    private static readonly Cave Corner = new((x, z) => z is 0 or 1 && x is >= -2 and <= 9 || x is 8 or 9 && z is >= 0 and < 40);

    private static List<(float Time, string Sound, Vector3 Place)> Listen(Cave cave, float seconds = 7200, bool inCave = true)
    {
        var scares = new CaveScares(5);
        var heard = new List<(float, string, Vector3)>();
        const float frame = 1 / 60f;
        for (int i = 0; i < seconds / frame; i++) scares.Update(frame, inCave, Ear, cave, (sound, place) => heard.Add((i * frame, sound, place)));
        return heard;
    }

    private static List<List<(float Time, string Sound, Vector3 Place)>> Scares(Cave cave)
    {
        var scares = new List<List<(float Time, string Sound, Vector3 Place)>>();
        foreach (var noise in Listen(cave))
            if (scares.Count > 0 && noise.Time - scares[^1][^1].Time < 1) scares[^1].Add(noise);
            else scares.Add([noise]);
        return scares;
    }

    [Fact]
    public void CavesHaveEveryKind_MinutesApart()
    {
        var scares = Scares(Hall);
        Assert.Equal([CaveScares.Breath, CaveScares.Claws, CaveScares.Pebbles, CaveScares.Run], scares.Select(s => s[0].Sound).Distinct().Order());
        for (int i = 1; i < scares.Count; i++) Assert.InRange(scares[i][0].Time - scares[i - 1][^1].Time, CaveScares.MinPause - 1, CaveScares.MaxPause + 60);
    }

    [Fact]
    public void ARunGoesStepByStepThroughTheCave()
    {
        foreach (var cave in new[] { Hall, Corner })
        {
            var runs = Scares(cave).Where(s => s[0].Sound == CaveScares.Run).ToList();
            Assert.NotEmpty(runs);
            foreach (var run in runs)
            {
                Assert.InRange(run.Count, CaveScares.MinSteps, CaveScares.MaxSteps);
                for (int i = 1; i < run.Count; i++)
                {
                    Assert.Equal(1, Vector3.Distance(run[i].Place, run[i - 1].Place), 3);
                    Assert.InRange(run[i].Time - run[i - 1].Time, 0.08f, 0.19f);
                }
            }
            // Some come closer, some flee.
            Assert.Contains(runs, r => Vector3.Distance(r[0].Place, Ear) > Vector3.Distance(r[^1].Place, Ear));
            Assert.Contains(runs, r => Vector3.Distance(r[0].Place, Ear) < Vector3.Distance(r[^1].Place, Ear));
        }
    }

    [Fact]
    public void NoisesComeFromWhereTheListenerCannotSee()
    {
        Assert.All(Listen(Hall), n => Assert.True(Vector3.Distance(n.Place, Ear) >= CaveScares.SightInTheDark));
        var behind = Listen(Corner);
        Assert.NotEmpty(behind);
        Assert.All(behind, n => Assert.True(Vector3.Distance(n.Place, Ear) >= CaveScares.Nearest));
        Assert.Contains(behind, n => Vector3.Distance(n.Place, Ear) < CaveScares.SightInTheDark);
        Assert.All(behind.Where(n => Vector3.Distance(n.Place, Ear) < CaveScares.SightInTheDark), n => Assert.True(CaveScares.IsBehindWall(n.Place, Ear, Corner)));
    }

    [Fact]
    public void LitHallsSmallHolesAndTheOpenAreSilent()
    {
        Assert.Empty(Listen(new Cave((x, z) => Math.Abs(x) < 40 && Math.Abs(z) < 40, lit: true)));
        Assert.Empty(Listen(new Cave((x, z) => Math.Abs(x) < 4 && Math.Abs(z) < 4)));
        Assert.Empty(Listen(Hall, inCave: false));
    }

    [Theory]
    [InlineData(CaveScares.Run, 5, 0.1f, 0.3f)]
    [InlineData(CaveScares.Pebbles, 1, 0.8f, 3.1f)]
    [InlineData(CaveScares.Claws, 1, 0.5f, 3.1f)]
    [InlineData(CaveScares.Breath, 1, 1f, 4.1f)]
    public void EveryNoiseHasItsSounds(string sound, int variants, float shortest, float longest)
    {
        var clips = SoundLibrary.Load(sound);
        Assert.Equal(variants, clips.Count);
        Assert.All(clips, c => Assert.InRange(c.Seconds, shortest, longest));
        Assert.All(clips, c => Assert.True(Math.Abs((int)c.Samples[0]) < 2000 && Math.Abs((int)c.Samples[^1]) < 500, "no clicks"));
    }
}
