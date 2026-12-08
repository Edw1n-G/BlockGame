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
}
