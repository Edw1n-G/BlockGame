using System.Numerics;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Tests;

public class WaySearchTests
{
    private static bool Dry(int x, int y, int z) => false;

    private static IReadOnlyList<Vector3>? Find(Vector3 from, Vector3 to, Func<int, int, int, bool> isSolid, Func<int, int, int, bool>? isFluid = null, int maxDrop = 1)
    {
        var search = new WaySearch(from, to, isSolid, isFluid ?? Dry, maxDrop: maxDrop);
        while (!search.Done) search.Advance(50);
        return search.Way;
    }

    private static readonly Vector3 Start = new(0.5f, 0, 0.5f), Goal = new(10.5f, 0, 4.5f);

    [Fact]
    public void OnOpenGround_TheWayIsOneStraightLine() =>
        Assert.Equal([Goal], Find(Start, Goal, (_, y, _) => y < 0)!);

    [Fact]
    public void ItLeadsThroughTheOnlyGap()
    {
        var way = Find(Start, Goal, (x, y, z) => y < 0 || x == 5 && y < 2 && z != -7)!;
        Assert.Contains(way, p => p.Z < -6);
        Assert.Equal(Goal, way[^1]);
    }

    [Fact]
    public void WaterIsWalkedAround_AndAnIslandIsOutOfReach()
    {
        bool Lake(int x, int y, int z) => y == -1 && x is >= 3 and <= 6 && z < 9;
        Assert.Contains(Find(Start, Goal, (x, y, z) => y < 0 && !Lake(x, y, z), Lake)!, p => p.Z > 9);
        bool Moat(int x, int y, int z) => y == -1 && Math.Max(Math.Abs(x - 10), Math.Abs(z - 4)) == 3;
        Assert.Null(Find(Start, Goal, (x, y, z) => y < 0 && !Moat(x, y, z), Moat));
    }

    [Fact]
    public void StepsOfOneBlockAreClimbed_HigherOnesNeedAStair()
    {
        // A terrace: one block high, then two.
        Assert.NotNull(Find(Start, Goal with { Y = 1 }, (x, y, _) => y < (x < 5 ? 0 : 1)));
        Func<int, int, int, bool> cliff = (x, y, _) => y < (x < 5 ? 0 : 2);
        Assert.Null(Find(Start, Goal with { Y = 2 }, cliff));
        Assert.NotNull(Find(Start, Goal with { Y = 2 }, (x, y, z) => cliff(x, y, z) || (x, y, z) == (4, 0, -6)));
        // Down it only goes for those who need not come back.
        Assert.Null(Find(Goal with { Y = 2 }, Start, cliff));
        Assert.NotNull(Find(Goal with { Y = 2 }, Start, cliff, maxDrop: 2));
    }

    [Fact]
    public void AStepUpNeedsRoomForTheHead() =>
        Assert.Null(Find(Start, Goal with { Y = 1 }, (x, y, _) => y < (x < 5 ? 0 : 1) || y == 2 && x == 4));

    [Fact]
    public void ItDoesNotCutCorners()
    {
        // Two walls that touch only at their corners.
        Assert.Null(Find(Start, Goal, (x, y, z) => y < 0 || y < 2 && (x == 5 && z <= 0 || x == 6 && z >= 1) || y < 2 && Math.Abs(x) + Math.Abs(z) > 40));
    }

    [Fact]
    public void AnUnreachableGoalEndsTheSearch_AfterALimitedNumberOfPlaces()
    {
        int asked = 0;
        var search = new WaySearch(Start, new Vector3(1000.5f, 50, 0.5f), (_, y, _) => { asked++; return y < 0; }, Dry);
        for (int i = 0; i < WaySearch.MaxPlaces / 100 + 1; i++) search.Advance(100);
        Assert.True(search.Done);
        Assert.Null(search.Way);
        Assert.True(asked < WaySearch.MaxPlaces * 40, $"{asked} blocks");
    }
}
