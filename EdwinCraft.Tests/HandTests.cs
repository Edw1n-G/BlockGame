using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Player;
using System.Numerics;

namespace EdwinCraft.Tests;

/// <summary>The first-person hand: how it moves and where the arm reaches.</summary>
public class HandTests
{
    private const float Frame = 1 / 60f;

    private static HandMotion Resting(ushort block = 1)
    {
        var motion = new HandMotion();
        for (int i = 0; i < 60; i++) motion.Update(Frame, block, 0, default, false);
        return motion;
    }

    [Fact]
    public void RestingHand_IsUpAndStill()
    {
        var motion = Resting();
        Assert.Equal(1, motion.Raised);
        Assert.Equal(0, motion.Swing);
        Assert.Equal(Vector2.Zero, motion.Offset);
    }

    [Fact]
    public void ChangingTheBlock_HappensOutOfView()
    {
        var motion = Resting(1);
        bool lowered = false;
        for (int i = 0; i < 60; i++)
        {
            ushort before = motion.Block;
            motion.Update(Frame, 2, 0, default, false);
            if (motion.Block != before) { Assert.Equal(0, motion.Raised); lowered = true; }
        }
        Assert.True(lowered);
        Assert.Equal(2, motion.Block);
        Assert.Equal(1, motion.Raised);
    }

    [Fact]
    public void OneHit_SwingsOnce_HoldingSwingsOn()
    {
        var motion = Resting();
        int Swinging(bool hitting)
        {
            int frames = 0;
            for (int i = 0; i < 120; i++)
            {
                motion.Update(Frame, 1, 0, default, hitting);
                if (motion.Swing > 0) frames++;
            }
            return frames;
        }
        motion.Hit();
        Assert.InRange(Swinging(false), 15, 19);
        Assert.InRange(Swinging(true), 105, 120);
    }

    [Fact]
    public void WalkingBobs_WithinLimits_AndSettlesAfterwards()
    {
        var motion = Resting();
        float left = 0, right = 0;
        for (int i = 0; i < 240; i++)
        {
            motion.Update(Frame, 1, 5, default, false);
            left = MathF.Min(left, motion.Offset.X);
            right = MathF.Max(right, motion.Offset.X);
            Assert.InRange(motion.Offset.Y, -HandMotion.BobHeight, 0);
        }
        Assert.InRange(right, HandMotion.BobWidth * 0.9f, HandMotion.BobWidth);
        Assert.InRange(-left, HandMotion.BobWidth * 0.9f, HandMotion.BobWidth);
        for (int i = 0; i < 120; i++) motion.Update(Frame, 1, 0, default, false);
        Assert.True(motion.Offset.Length() < 1e-3f);
    }

    [Fact]
    public void Turning_LeavesTheHandBehind_AlsoAcrossTheFullCircle()
    {
        var motion = Resting();
        motion.Update(Frame, 1, 0, new Vector2(179, 0), false);
        for (int i = 0; i < 120; i++) motion.Update(Frame, 1, 0, new Vector2(179, 0), false);
        motion.Update(Frame, 1, 0, new Vector2(-179, 0), false); // Two degrees to the right.
        Assert.InRange(motion.Offset.X, -0.01f, -0.005f);
        for (int i = 0; i < 20; i++) motion.Update(Frame, 1, 0, new Vector2(i * 40, 0), false);
        Assert.Equal(HandMotion.MaxLag, motion.Offset.Length(), 3);
    }

    private static readonly CharacterModel Player =
        CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters"))["player"];

    [Fact]
    public void Arm_ReachesFromShoulderToHand_AndHidesTheRestOfTheBody()
    {
        var arm = FirstPersonArm.Of(Player)!;
        Vector3 shoulder = new(0.36f, -0.42f, -0.12f), hand = new(0.22f, -0.15f, -0.5f), motion = new(0, 0.1f, 0);
        arm.Update(shoulder, hand, new Vector3(0.5f, -1, 0), Matrix4x4.CreateTranslation(motion));
        var (min, max) = CharacterTests.Bounds(Player, arm.Pose);
        // The finger tips go a little past the palm; nothing else leaves the space between shoulder and hand.
        Assert.InRange(min.Z, hand.Z - 0.12f, hand.Z - 0.02f);
        Assert.InRange(max.Z, shoulder.Z - 0.02f, shoulder.Z + 0.1f);
        Assert.InRange(max.Y, hand.Y + 0.1f, hand.Y + 0.25f);
        Assert.InRange(min.Y, shoulder.Y - 0.1f, shoulder.Y + 0.2f);
        Assert.InRange(max.X - min.X, 0.1f, 0.4f);
    }

    [Fact]
    public void ModelsWithoutAnArm_HaveNone() =>
        Assert.Null(FirstPersonArm.Of(CharacterModel.Parse("""{ "parts": [ { "name": "armR" }, { "name": "forearmR" } ] }""", "shapes")));
}
