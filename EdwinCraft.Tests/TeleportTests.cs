using System.Numerics;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Engine;
using EdwinCraft.Input;
using EdwinCraft.Player;

namespace EdwinCraft.Tests;

public class TeleportTargetTests
{
    [Theory]
    [InlineData("100 -250", 100, 42, -250)]
    [InlineData("100,-250", 100, 42, -250)]
    [InlineData("  1.5 ; 2.5 ", 1.5f, 42, 2.5f)]
    [InlineData("10 64 20", 10, 64, 20)]
    [InlineData("10,64,20", 10, 64, 20)]
    [InlineData("1,5 2,5", 1.5f, 42, 2.5f)]
    [InlineData("-3.25 70 1e3", -3.25f, 70, 1000)]
    public void ReadsTwoOrThreeNumbers(string text, float x, float y, float z)
    {
        Assert.True(TeleportTarget.TryParse(text, currentY: 42, out var target));
        Assert.Equal(new Vector3(x, y, z), target);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("10")]
    [InlineData("1 2 3 4")]
    [InlineData("a b")]
    [InlineData("NaN 0")]
    [InlineData("Infinity 0")]
    [InlineData("2000000 0")]
    public void RefusesAnythingElse(string? text)
    {
        Assert.False(TeleportTarget.TryParse(text, currentY: 42, out _));
    }
}

[Collection("ProcessWide")]
public class PlayerTeleportTests
{
    [Fact]
    public void TeleportMovesAndSwitchesToFlying()
    {
        using var session = new EngineSession(new GameSettings());
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        player.ToggleWalkMode();
        Assert.True(player.IsWalking);

        player.Teleport(new Vector3(500, 80, -300));

        Assert.False(player.IsWalking);
        Assert.Equal(new Vector3(500, 80, -300), player.Camera.Position);
    }
}
