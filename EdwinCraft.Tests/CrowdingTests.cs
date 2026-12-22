using System.Numerics;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Tests;

public class CrowdingTests
{
    private static readonly CharacterBody Person = CharacterBody.Person, Cow = new(0.8f, 1.35f, 1.0f, 0.85f);
    private static readonly Vector3 Far = new(1000, 0, 1000);

    private static Npc At(float x, float z, int seed = 1) => new(
        CharacterModel.Parse("""{ "parts": [ { "name": "body" } ], "clips": { "idle": { "length": 1, "keys": {} } } }""", "test"),
        new Vector3(x, 0, z), (_, y, _) => y < 0, (_, _, _) => false, new Random(seed));

    [Fact]
    public void Push_PointsAwayFromTheNeighbour_AndEndsWhenTheyAreApart()
    {
        var push = Crowding.Push(Vector3.Zero, 0, Person, new Vector3(0.3f, 0, 0), 0, Person);
        Assert.True(push.X < 0 && push.Y == 0);
        Assert.Equal(Vector2.Zero, Crowding.Push(Vector3.Zero, 0, Person, new Vector3(Person.Width + 0.01f, 0, 0), 0, Person));
        Assert.Equal(Vector2.Zero, Crowding.Push(Vector3.Zero, 0, Person, new Vector3(0.1f, Person.Height + 0.1f, 0), 0, Person));
    }

    [Fact]
    public void ALongBody_PushesAtItsNose_ButNotBesideIt()
    {
        // The cow looks along +Z.
        Assert.True(Crowding.Push(new Vector3(0, 0, 1.1f), 0, Person, Vector3.Zero, 0, Cow).Y > 0);
        Assert.Equal(Vector2.Zero, Crowding.Push(new Vector3(1.1f, 0, 0), 0, Person, Vector3.Zero, 0, Cow));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.4f, 1.2f)]
    public void CrossedOrIdenticalBodies_StillGetADirection(float offset, float yaw)
    {
        var push = Crowding.Push(Vector3.Zero, 0, Cow, new Vector3(offset, 0, 0), yaw, Cow);
        Assert.InRange(push.Length(), 0.1f, Crowding.MaxSpeed + 0.001f);
    }

    [Fact]
    public void OverlappingNpcs_MoveApart()
    {
        Npc a = At(0.5f, 0.5f), b = At(0.6f, 0.5f, 2);
        for (int i = 0; i < 60; i++)
        {
            Crowding.Update([a, b], Far);
            a.Update(1 / 60f);
            b.Update(1 / 60f);
        }
        var gap = a.Body.Position - b.Body.Position;
        Assert.True(new Vector2(gap.X, gap.Z).Length() > Person.Width * 0.85f);
    }

    [Fact]
    public void AnNpc_GivesWayToThePlayer()
    {
        var npc = At(0.5f, 0.5f);
        Crowding.Update([npc], new Vector3(0.2f, 0, 0.5f));
        Assert.True(npc.Crowd.X > 0);
        Crowding.Update([npc], Far);
        Assert.Equal(Vector2.Zero, npc.Crowd);
    }
}
