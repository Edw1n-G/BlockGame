using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public class NearbyHumsTests
{
    private static readonly Vector3 Ear = new(0.5f, 1.6f, 0.5f);

    private static void Listen(NearbyHums hums, Vector3 ear, Func<int, int, int, string?> humAt, float seconds = 2)
    {
        for (float t = 0; t < seconds; t += 1 / 60f) hums.Update(ear, 1 / 60f, humAt);
    }

    [Fact]
    public void TheNearestBlockOfEverySoundIsHeard()
    {
        var hums = new NearbyHums();
        Listen(hums, Ear, (x, y, z) => (x, y, z) switch { (3, 1, 0) or (-6, 1, 0) => "fire", (0, 5, 0) => "lava", _ => null });
        Assert.Equal(2, hums.Heard.Count);
        var fire = hums.Heard.Single(h => h.Sound == "fire");
        Assert.Equal(new Vector3(3.5f, 1.5f, 0.5f), fire.Position);
        Assert.Equal(1, fire.Loudness, 3);
    }

    [Fact]
    public void ItGetsQuieterWithTheDistance_AndEndsAtTheReach()
    {
        Func<int, int, int, string?> fire = (x, y, z) => (x, y, z) == (0, 1, 0) ? "fire" : null;
        var hums = new NearbyHums();
        Listen(hums, Ear, fire);
        Listen(hums, Ear + new Vector3(8, 0, 0), fire);
        Assert.InRange(Assert.Single(hums.Heard).Loudness, 0.2f, 0.6f);
        Listen(hums, Ear + new Vector3(30, 0, 0), fire);
        Assert.Empty(hums.Heard);
    }

    [Fact]
    public void AFireThatGoesOutFadesAway()
    {
        bool burning = true;
        var hums = new NearbyHums();
        Func<int, int, int, string?> fire = (x, y, z) => burning && (x, y, z) == (2, 1, 0) ? "fire" : null;
        Listen(hums, Ear, fire);
        burning = false;
        // The rest of this look, the whole next one and a bit of the fade.
        Listen(hums, Ear, fire, 0.8f);
        Assert.InRange(hums.Heard is [var hum] ? hum.Loudness : 0, 0, 0.99f);
        Listen(hums, Ear, fire);
        Assert.Empty(hums.Heard);
        burning = true;
        Listen(hums, Ear, fire);
        Assert.Equal(1, Assert.Single(hums.Heard).Loudness, 3);
    }

    [Fact]
    public void EveryHumOfTheContentHasItsSound()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.Equal("fire_loop", registry.GetHum(registry.GetBlockId("core:furnace_lit")));
        Assert.Null(registry.GetHum(registry.GetBlockId("core:furnace")));
        foreach (string sound in Enumerable.Range(1, registry.BlockCount - 1).Select(id => registry.GetHum((ushort)id)).OfType<string>().Distinct())
            Assert.NotEmpty(SoundLibrary.Load(sound));
    }
}
