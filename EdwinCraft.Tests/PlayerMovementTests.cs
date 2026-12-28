using EdwinCraft.Core.Engine;
using System.Numerics;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class PlayerMovementTests
{
    [Fact]
    public void KeyboardDiagonalMovementHasNormalSpeedAndTriggersStreaming()
    {
        var input = new InputManager();
        var keyboard = new FakeKeyboard();
        input.InitializeDevices(keyboard, new FakeMouse());
        using var session = new EngineSession(new GameSettings());
        using var player = new PlayerCharacter(Vector3.Zero, input, session.World, session.Physics, session.Rules);
        using var movement = new PlayerMovement(player, input, new GameSettings { PlayerMoveSpeed = 32 });
        int changes = 0;
        player.OnChunkChanged += _ => changes++;
        keyboard.PressKey(Key.W); keyboard.PressKey(Key.D);
        movement.MovementUpdate(1);
        Assert.InRange(player.Camera.Position.Length(), 31.999f, 32.001f);
        Assert.True(player.Camera.Position.X > 0 && player.Camera.Position.Z < 0);
        Assert.Equal(1, changes);
        keyboard.ReleaseKey(Key.W); keyboard.ReleaseKey(Key.D);
        var stopped = player.Camera.Position;
        movement.MovementUpdate(1);
        Assert.Equal(stopped, player.Camera.Position);
    }

    [Fact]
    public void HoldingLeftControlSprintsInFlight()
    {
        var input = new InputManager();
        var keyboard = new FakeKeyboard();
        input.InitializeDevices(keyboard, new FakeMouse());
        using var session = new EngineSession(new GameSettings());
        using var player = new PlayerCharacter(Vector3.Zero, input, session.World, session.Physics, session.Rules);
        using var movement = new PlayerMovement(player, input, new GameSettings { PlayerMoveSpeed = 10 });
        keyboard.PressKey(Key.W); keyboard.PressKey(Key.ControlLeft);
        movement.MovementUpdate(1);
        Assert.InRange(player.Camera.Position.Length(), 10 * PlayerMovement.SprintFlightMultiplier - 0.001f, 10 * PlayerMovement.SprintFlightMultiplier + 0.001f);
        keyboard.ReleaseKey(Key.ControlLeft);
        var before = player.Camera.Position;
        movement.MovementUpdate(1);
        Assert.InRange((player.Camera.Position - before).Length(), 9.999f, 10.001f);
    }

    [Fact]
    public void DebugCameraResetsLookAndMovesWithoutStreamingThenReturnsToPlayer()
    {
        var input = new SampleInput();
        using var session = new EngineSession(new GameSettings());
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        using var movement = new PlayerMovement(player, input, new GameSettings { PlayerMoveSpeed = 32 });
        var debug = new Camera(Vector3.Zero);
        int changes = 0;
        player.OnChunkChanged += _ => changes++;
        movement.SetActiveCamera(debug);
        movement.MovementUpdate(1);
        Assert.Equal(1, input.Resets);
        Assert.InRange(debug.Position.Length(), 7.999f, 8.001f);
        Assert.Equal(Vector3.Zero, player.Camera.Position);
        Assert.Equal(0, changes);
        movement.UsePlayerCamera();
        movement.MovementUpdate(4);
        Assert.Equal(2, input.Resets);
        Assert.Equal(1, changes);
    }

    private sealed class SampleInput : IMovementInput
    {
        public int Resets;
        public MovementSample Read(double deltaSeconds) => new(Vector3.UnitZ, Vector2.Zero, .25f);
        public void ResetLook() => Resets++;
    }
}
