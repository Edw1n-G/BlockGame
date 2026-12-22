using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class SurroundingsTests
{
    private static Surroundings LookAround(Func<int, int, int, bool> isWall, float y = 1.6f)
    {
        var around = new Surroundings();
        for (int i = 0; i < 60; i++) around.Update(new Vector3(0.5f, y, 0.5f), isWall);
        return around;
    }

    /// <summary>A hollow box: walls from <paramref name="half"/> blocks on, a ceiling at <paramref name="height"/>.</summary>
    private static Func<int, int, int, bool> Room(int half, int height) =>
        (x, y, z) => y < 0 || y >= height || Math.Abs(x) >= half || Math.Abs(z) >= half;

    [Fact]
    public void OpenLandHasNoEcho_NeitherHasAValley()
    {
        Assert.Equal(0, LookAround((_, y, _) => y < 0).Enclosure);
        Assert.Equal(0, LookAround((x, y, _) => y < 0 || y < Math.Abs(x) - 5).Enclosure);
        Assert.Equal(0, RoomEffect.Room.For(0, 0, false).Reverb);
        Assert.Equal(1, RoomEffect.Room.For(0, 0, false).Outside);
    }

    [Fact]
    public void ACaveHallRingsLongerThanAHut()
    {
        var hut = LookAround(Room(3, 3));
        var hall = LookAround(Room(14, 12));
        Assert.Equal(1, hut.Enclosure);
        Assert.Equal(1, hall.Enclosure);
        Assert.InRange(hut.Size, 1, 4);
        Assert.InRange(hall.Size, 9, 16);
        var small = RoomEffect.Room.For(hut.Enclosure, hut.Size, false);
        var large = RoomEffect.Room.For(hall.Enclosure, hall.Size, false);
        Assert.True(large.Reverb > 1.5f * small.Reverb);
        Assert.InRange(large.Outside, 0.05f, 0.3f);
        Assert.InRange(small.DecaySeconds, 0.4f, 1.5f);
        Assert.InRange(large.DecaySeconds, 2.5f, 5);
    }

    [Fact]
    public void LeavingACaveFadesTheEchoOut()
    {
        var around = LookAround(Room(5, 5));
        float before = around.Enclosure;
        around.Update(new Vector3(0.5f, 1.6f, 0.5f), (_, y, _) => y < 0);
        Assert.InRange(around.Enclosure, 0.5f, before);
        for (int i = 0; i < 20; i++) around.Update(new Vector3(0.5f, 1.6f, 0.5f), (_, y, _) => y < 0);
        Assert.Equal(0, around.Enclosure);
        Assert.Equal(0, around.Size);
    }

    [Fact]
    public void WaterTakesTheTreble_AndTinyChangesAreIgnored()
    {
        var dry = RoomEffect.Room.For(0.5f, 6, false);
        Assert.Equal(1, dry.Treble);
        Assert.InRange(RoomEffect.Room.For(0.5f, 6, true).Treble, 0, 0.1f);
        Assert.False(dry.DiffersFrom(RoomEffect.Room.For(0.51f, 6.1f, false)));
        Assert.True(dry.DiffersFrom(RoomEffect.Room.For(0.9f, 6, false)));
        Assert.True(dry.DiffersFrom(RoomEffect.Room.For(0.5f, 6, true)));
    }
}
