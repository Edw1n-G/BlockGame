using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Tests;

public class JumpSoundsTests
{
    /// <summary>Drops a body onto the ground at y 0 and returns what is heard, looking at it every <paramref name="ticksPerLook"/> ticks.</summary>
    private static List<JumpSound> Listen(float height, Func<int, bool>? jump = null, bool water = false, int ticks = 180, int ticksPerLook = 1)
    {
        var body = new PlayerBody(new Vector3(0.5f, height, 0.5f), (_, y, _) => y < (water ? -20 : 0), (_, y, _) => water && y < 0);
        var sounds = new JumpSounds();
        var heard = new List<JumpSound>();
        for (int i = 0; i < ticks; i++)
        {
            body.Step(1 / 60f, Vector2.Zero, jump?.Invoke(i) ?? false);
            if (i % ticksPerLook == 0 && sounds.Update(body) is { } sound) heard.Add(sound);
        }
        return heard;
    }

    [Fact]
    public void AJumpPushesOffAndLandsWithoutAThud()
    {
        var heard = Listen(0, i => i == 30);
        Assert.Equal(2, heard.Count);
        Assert.Equal(JumpSounds.PushOff, heard[0].Feet);
        Assert.True(heard[1].Feet > heard[0].Feet);
        Assert.All(heard, sound => Assert.Equal(0, sound.Thud));
    }

    [Fact]
    public void ADeeperFallIsLouderAndThuds()
    {
        var step = Assert.Single(Listen(1));
        var fall = Assert.Single(Listen(4));
        var deep = Assert.Single(Listen(20));
        Assert.Equal(0, step.Thud);
        Assert.True(fall.Feet > step.Feet && deep.Feet > fall.Feet);
        Assert.True(fall.Thud > 0 && deep.Thud > fall.Thud);
        Assert.InRange(deep.Thud, 0, 1);
    }

    [Fact]
    public void StandingAndFallingIntoWaterAreSilent()
    {
        Assert.Empty(Listen(0));
        Assert.Empty(Listen(5, water: true));
    }

    [Fact]
    public void HoppingIsHeardAlsoWhenALookMissesTheGround()
    {
        int landings = Listen(0, _ => true, ticksPerLook: 1).Count(s => s.Feet > JumpSounds.PushOff);
        Assert.InRange(landings, 3, 6);
        Assert.InRange(Listen(0, _ => true, ticksPerLook: 3).Count(s => s.Feet > JumpSounds.PushOff), landings - 1, landings);
    }

    [Fact]
    public void ABodyThatWasNotThereBeforeIsSilent()
    {
        var sounds = new JumpSounds();
        var body = new PlayerBody(new Vector3(0.5f, 5, 0.5f), (_, y, _) => y < 0);
        while (body.VerticalVelocity > -10) body.Step(1 / 60f, Vector2.Zero, false);
        Assert.Null(sounds.Update(body));
        Assert.Null(sounds.Update(null)); // flying from here on
        while (!body.OnGround) body.Step(1 / 60f, Vector2.Zero, false);
        Assert.Null(sounds.Update(body));
    }
}
