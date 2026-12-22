using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class FishSchoolsTests
{
    private const float Step = 1 / 30f;

    /// <summary>A lake 40 blocks wide and up to 8 deep with sloping shores and a pillar; its surface is y -1.</summary>
    private static bool Lake(int x, int y, int z)
    {
        float distance = MathF.Sqrt(x * x + z * z);
        return y < 0 && y > -9 + (int)(distance * 0.4f) && !(x is > 4 and < 8 && z is > 4 and < 8);
    }

    private static void Run(FishSchools schools, float seconds, Vector3 viewer, Func<int, int, int, bool> water, Action? each = null)
    {
        for (float t = 0; t < seconds; t += Step)
        {
            schools.Update(Step, viewer, water);
            each?.Invoke();
        }
    }

    [Fact]
    public void FishStayInTheWater_WithRoomAboveTheirBacks()
    {
        for (int seed = 0; seed < 6; seed++)
        {
            var schools = new FishSchools(seed);
            int most = 0;
            Run(schools, 120, new Vector3(0, 3, 0), Lake, () =>
            {
                most = Math.Max(most, schools.SchoolCount);
                foreach (var fish in schools.Fishes)
                {
                    var p = fish.Position;
                    Assert.True(Lake((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z)), $"seed {seed}: fish at {p}");
                    Assert.True(p.Y < -0.25f);
                    Assert.Equal(1, fish.Facing.Length(), 2);
                }
            });
            Assert.InRange(most, 2, FishSchools.MaxSchools);
        }
    }

    [Fact]
    public void FishKeepMoving_AndStayWithTheirSchool()
    {
        var schools = new FishSchools(4);
        var viewer = new Vector3(0, -30, 0);
        Run(schools, 20, viewer, (_, _, _) => true);
        var before = schools.Fishes.ToArray();
        Run(schools, 2, viewer, (_, _, _) => true);
        var now = schools.Fishes.ToArray();
        Assert.True(before.Length > 0);
        Assert.Equal(before.Length, now.Length);
        for (int i = 0; i < now.Length; i++) Assert.InRange((now[i].Position - before[i].Position).Length(), 0.3f, 12);
        // Every fish has another one of its kind near it.
        Assert.All(now, a => Assert.True(now.Count(b => b.Kind == a.Kind && (b.Position - a.Position).Length() < 5) > 1));
    }

    [Fact]
    public void ACloseViewerScaresThem()
    {
        var schools = new FishSchools(4);
        Run(schools, 10, new Vector3(0, -30, 0), (_, _, _) => true);
        var viewer = schools.Fishes[0].Position;
        float Near() => schools.Fishes.ToArray().Min(f => (f.Position - viewer).Length());
        Assert.True(Near() < 0.1f);
        Run(schools, 3, viewer, (_, _, _) => true);
        Assert.True(Near() > 3, $"{Near()}");
    }

    [Fact]
    public void NoFishOnLandOrInPuddles_AndADrainedLakeLosesThem()
    {
        var schools = new FishSchools(4);
        Run(schools, 60, Vector3.Zero, (_, _, _) => false);
        Run(schools, 60, Vector3.Zero, (_, y, _) => y == -1);
        Assert.Equal(0, schools.Count);
        Run(schools, 20, Vector3.Zero, (_, y, _) => y < 0);
        Assert.True(schools.Count > 0);
        Run(schools, FishSchools.FadeSeconds + 0.1f, Vector3.Zero, (_, _, _) => false);
        Assert.Equal(0, schools.Count);
    }

    [Fact]
    public void SchoolsLeftBehindGoAway_AndAWrapTakesThemAlong()
    {
        var schools = new FishSchools(4);
        Run(schools, 20, Vector3.Zero, (_, y, _) => y < 0);
        var before = schools.Fishes.ToArray();
        var offset = new Vector3(1000, 0, -500);
        schools.Shift(offset);
        for (int i = 0; i < before.Length; i++) Assert.Equal(before[i].Position + offset, schools.Fishes[i].Position);
        Run(schools, FishSchools.FadeSeconds + 0.1f, Vector3.Zero, (_, y, _) => y < 0);
        Assert.All(schools.Fishes.ToArray(), f => Assert.True(f.Position.Length() < 60));
    }

    [Fact]
    public void TheTailBeats_TheHeadHardlyMoves()
    {
        static Vector3[] Pose(float phase)
        {
            var corners = new Vector3[FishShape.Vertices];
            FishShape.Pose(new FishSchools.Fish { Facing = Vector3.UnitX, TailPhase = phase, Scale = 1 }, corners, new Vector3[FishShape.Vertices]);
            return corners;
        }
        Vector3[] a = Pose(0), b = Pose(MathF.PI);
        Assert.InRange(a.Max(c => c.X) - a.Min(c => c.X), FishShape.Length * 0.95f, FishShape.Length * 1.05f);
        for (int i = 0; i < a.Length; i++)
        {
            float moved = (a[i] - b[i]).Length();
            if (a[i].X > 0.25f) Assert.True(moved < 0.01f);
            if (a[i].X < -0.3f) Assert.True(moved > 0.1f);
        }
    }
}
