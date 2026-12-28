using System.Numerics;
using EdwinCraft.Networking;
using EdwinCraft.Player;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

public class OtherPlayersTests
{
    [Fact]
    public void APointIsWhereTheProjectionPutsIt()
    {
        var camera = new Camera(new Vector3(3, 5, -2)) { AspectRatio = 1.5f };
        camera.Rotate(70, 20);
        var matrix = camera.GetViewMatrix() * Matrix4x4.CreatePerspectiveFieldOfView(50 * MathF.PI / 180, 1.5f, 0.1f, 100);
        var random = new Random(1);
        int inside = 0;
        for (int i = 0; i < 300; i++)
        {
            var point = camera.Position + new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 40;
            var clip = Vector4.Transform(point, matrix);
            var expected = new Vector2(clip.X / clip.W / 2 + 0.5f, 0.5f - clip.Y / clip.W / 2);
            bool visible = clip.W > 0.1f && expected is { X: > 0 and < 1, Y: > 0 and < 1 };
            var at = OtherPlayers.Project(camera, 50, point);
            Assert.Equal(visible, at != null);
            if (at == null) continue;
            inside++;
            Assert.True(Vector2.Distance(expected, at.Value) < 1e-3f);
        }
        Assert.True(inside > 10);
    }

    [Fact]
    public void NamesShowOnlyForPlayersInSight_AndTheListHasEveryone()
    {
        var camera = new Camera(Vector3.Zero); // Looks along -Z.
        (int, Vector3)[] places = [(2, new Vector3(0, -1, -10)), (3, new Vector3(1, -1, -20)), (4, new Vector3(0, -1, -OtherPlayers.MaxDistance - 1)), (5, new Vector3(0, -1, 10)), (6, new Vector3(-1, -1, -15))];
        var others = new OtherPlayers(() => 1, () => places, () => 45, (_, to) => to.X < 0);
        others.BeforeRender(camera, false);
        Assert.Empty(others.Tags); // Names not known yet.
        others.OnPlayers(new PlayerListPacket(1, [(1, "ich"), (2, "nah"), (3, "fern"), (4, "zu fern"), (5, "hinten"), (6, "versteckt"), (7, "Neu")]));
        others.BeforeRender(camera, false);
        Assert.Equal(["fern", "nah"], others.Tags.Select(t => t.Name)); // The nearer one is drawn over the other.
        Assert.Equal(["fern", "hinten", "ich", "nah", "Neu", "versteckt", "zu fern"], others.Everyone.Select(p => p.Name));
        Assert.Equal("ich", Assert.Single(others.Everyone, p => p.Self).Name);
        Assert.Null(others.Everyone.Single(p => p.Name == "Neu").Distance);
        Assert.Equal(10, others.Everyone.Single(p => p.Name == "hinten").Distance!.Value, 0.1f);
    }
}
