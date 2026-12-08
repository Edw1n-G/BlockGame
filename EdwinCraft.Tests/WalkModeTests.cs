using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public class WalkModeTests
{
    private static EngineSession FloorWorld()
    {
        var session = new EngineSession(new GameSettings());
        var stone = new ushort[ChunkData.BlockCount];
        Array.Fill(stone, session.BlockRegistry.GetBlockId("core:stone"));
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, -1, 0, 0)] = new ChunkData(new ChunkCoord(0, -1, 0, 0), stone);
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = new ChunkData(new ChunkCoord(0, 0, 0, 0));
        return session;
    }

    [Fact]
    public void UnloadedChunksAreSolidForMovement()
    {
        using var session = FloorWorld();
        Assert.True(session.World.IsSolidForMovement(3, -1, 3));
        Assert.False(session.World.IsSolidForMovement(3, 0, 3));
        Assert.True(session.World.IsSolidForMovement(3, 16, 3));
        Assert.True(session.World.IsSolidForMovement(-1, 0, 3));
    }

    [Fact]
    public void WalkingFallsToTheFloorAndStopsAtUnloadedChunks()
    {
        using var session = FloorWorld();
        var input = new InputManager();
        var keyboard = new FakeKeyboard();
        input.InitializeDevices(keyboard, new FakeMouse());
        using var player = new PlayerCharacter(new Vector3(8.5f, 10, 0.5f), input, session.World, session.Physics);
        using var movement = new PlayerMovement(player, input, new GameSettings());

        player.ToggleWalkMode();
        Assert.True(player.IsWalking);
        for (int i = 0; i < 120; i++) movement.MovementUpdate(1.0 / 60);
        Assert.Equal(PlayerBody.EyeHeight, player.Camera.Position.Y, 3);
        Assert.True(player.Body!.OnGround);

        // The default camera faces -Z; chunk (0,0,-1) is not loaded, so z = 0 is a wall.
        keyboard.PressKey(Key.W);
        for (int i = 0; i < 60; i++) movement.MovementUpdate(1.0 / 60);
        Assert.Equal(PlayerBody.HalfWidth, player.Camera.Position.Z, 3);

        // Down does nothing while walking; toggling back restores flight.
        keyboard.ReleaseKey(Key.W);
        keyboard.PressKey(Key.ShiftLeft);
        movement.MovementUpdate(1.0 / 60);
        Assert.Equal(PlayerBody.EyeHeight, player.Camera.Position.Y, 3);
        player.ToggleWalkMode();
        Assert.False(player.IsWalking);
        movement.MovementUpdate(0.5);
        Assert.True(player.Camera.Position.Y < 0);
    }

    [Fact]
    public void FallingIntoTheVoidPutsThePlayerBackUpFlying()
    {
        var session = new EngineSession(new GameSettings());
        using var _ = session;
        // Loaded air all the way down, as over a node tree with no ground.
        for (int y = (int)MathF.Floor(PlayerCharacter.VoidY / 16) - 2; y <= 0; y++)
            session.ChunkProvider.Chunkdata[new ChunkCoord(0, y, 0, 0)] = new ChunkData(new ChunkCoord(0, y, 0, 0));
        var input = new InputManager();
        input.InitializeDevices(new FakeKeyboard(), new FakeMouse());
        using var player = new PlayerCharacter(new Vector3(8.5f, 10, 8.5f), input, session.World, session.Physics);

        player.ToggleWalkMode();
        for (int i = 0; i < 60 * 60 && player.IsWalking; i++) player.Walk(1f / 60, Vector2.Zero, false);
        Assert.False(player.IsWalking);
        Assert.Equal(new Vector3(8.5f, PlayerCharacter.RescueY, 8.5f), player.Camera.Position);
    }

    [Fact]
    public void DoubleTappingSpaceSwitchesBetweenFlyingAndWalking()
    {
        using var session = FloorWorld();
        using var scope = session.Activate();
        var input = new InputManager();
        input.InitializeDevices(new FakeKeyboard(), new FakeMouse());
        using var player = new PlayerCharacter(new Vector3(8.5f, 10, 0.5f), input, session.World, session.Physics);
        double now = 100;
        player.Clock = () => now;

        input.KeyDown(null!, Key.Space, 0);
        now += 0.5; // Too slow: not a double tap.
        input.KeyDown(null!, Key.Space, 0);
        Assert.False(player.IsWalking);
        now += 0.2;
        input.KeyDown(null!, Key.Space, 0);
        Assert.True(player.IsWalking);
        now += 0.1; // The press that completed a double tap doesn't start another.
        input.KeyDown(null!, Key.Space, 0);
        Assert.True(player.IsWalking);
        now += 0.1;
        input.KeyDown(null!, Key.Space, 0);
        Assert.False(player.IsWalking);
    }
}
