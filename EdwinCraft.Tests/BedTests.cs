using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class BedTests
{
    [Fact]
    public void SleepingSkipsOnlyTheNight()
    {
        Assert.True(Sleep.CanSleep(0f));       // midnight
        Assert.True(Sleep.CanSleep(0.9f));     // late evening
        Assert.False(Sleep.CanSleep(0.5f));    // noon
        Assert.False(Sleep.CanSleep(DayCycle.StartTime));
        Assert.Equal(Sleep.WakeTime, Sleep.TimeAfterSleeping(0.05f));
        Assert.Equal(0.5f, Sleep.TimeAfterSleeping(0.5f));
        // Waking up is daytime: you cannot sleep again right away.
        Assert.False(Sleep.CanSleep(Sleep.WakeTime));
    }

    [Fact]
    public void UsingABedWhileWalkingSetsTheRespawnPointAndRespawnStandsOnIt()
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        var registry = session.BlockRegistry;
        ushort bed = registry.GetRoleBlock(BlockRoles.Bed);
        Assert.Equal(registry.GetBlockId("core:bed"), bed);
        var ground = new ushort[ChunkData.BlockCount];
        Array.Fill(ground, registry.GetBlockId("core:stone"));
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, -1, 0, 0)] = new ChunkData(new ChunkCoord(0, -1, 0, 0), ground);
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = new ChunkData(new ChunkCoord(0, 0, 0, 0));
        session.World.SetBlock(8, 0, 8, bed);

        var input = new InputManager();
        var mouse = new FakeMouse();
        input.InitializeDevices(new FakeKeyboard(), mouse);
        var start = new Vector3(8.5f, 2.2f, 8.5f);
        using var player = new PlayerCharacter(start, input, session.World, session.Physics);
        player.Camera.Rotate(0, 89); // Look straight down at the bed.
        int slept = 0;
        player.Slept += () => slept++;

        // Flying (creative) builds on the bed as on any block.
        player.SelectSlot(0);
        input.OnMouseClick(mouse, MouseButton.Right, Vector2.Zero);
        Assert.Equal(0, slept);
        Assert.Null(player.Bed);
        Assert.NotEqual(0, session.World.GetBlockAt(8, 1, 8));
        session.World.SetBlock(8, 1, 8, 0);

        // Walking uses it: no block is placed, the bed becomes the respawn point.
        player.ToggleWalkMode();
        input.OnMouseClick(mouse, MouseButton.Right, Vector2.Zero);
        Assert.Equal(1, slept);
        Assert.Equal((8, 0, 8), player.Bed);
        Assert.Equal(0, session.World.GetBlockAt(8, 1, 8));
        Assert.Equal(new Vector3(8.5f, 1 + EdwinCraft.Core.PhysicsSystem.PlayerBody.EyeHeight, 8.5f), player.SpawnPoint);

        // Dying puts the player back on the bed, walking.
        player.Teleport(new Vector3(40, 30, 40));
        player.Respawn();
        Assert.True(player.IsWalking);
        Assert.Equal(player.SpawnPoint, player.Camera.Position);

        // The bed is saved with the player.
        var save = player.CaptureSave();
        Assert.Equal([8, 0, 8], save.Bed);
        using var restored = new PlayerCharacter(start, input, session.World, session.Physics);
        restored.Restore(save);
        Assert.Equal((8, 0, 8), restored.Bed);

        // Without the bed the player respawns at the start, flying.
        session.World.SetBlock(8, 0, 8, 0);
        player.Respawn();
        Assert.Null(player.Bed);
        Assert.False(player.IsWalking);
        Assert.Equal(start, player.Camera.Position);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABedOutOfSightIsCheckedOnceItsChunkIsLoaded(bool stands)
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        var start = new Vector3(500.5f, 90, 8.5f);
        using var player = new PlayerCharacter(start, new InputManager(), session.World, session.Physics);
        player.SleepIn(8, 0, 8);
        player.Teleport(new Vector3(400, 30, 40));
        player.Respawn();
        var onBed = new Vector3(8.5f, 1 + EdwinCraft.Core.PhysicsSystem.PlayerBody.EyeHeight, 8.5f);
        Assert.Equal((8, 0, 8), player.Bed);
        // Nothing is loaded yet: the player waits on the spot.
        for (int i = 0; i < 60; i++) player.Walk(1 / 60f, Vector2.Zero, false);
        Assert.True(Vector3.Distance(onBed, player.Camera.Position) < 0.01f);

        var chunk = new ChunkData(new ChunkCoord(0, 0, 0, 0));
        if (stands) chunk.SetBlock(8, 0, 8, session.BlockRegistry.GetRoleBlock(BlockRoles.Bed));
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = chunk;
        for (int i = 0; i < 60; i++) player.Walk(1 / 60f, Vector2.Zero, false);
        Assert.Equal(stands ? (8, 0, 8) : null, player.Bed);
        Assert.Equal(stands, player.IsWalking);
        Assert.True(Vector3.Distance(stands ? onBed : start, player.Camera.Position) < 0.01f);
        Assert.Equal(EdwinCraft.Core.Player.PlayerHealth.Max, player.Health.Health);
    }

    [Fact]
    public void PlayerSaveWithoutABedLoadsWithNone()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, PlayerSave.FileName), """{ "X": 1, "Y": 2, "Z": 3, "Yaw": 0, "Pitch": 0, "Walking": true, "SelectedBlock": null }""");
            Assert.Null(PlayerSave.TryLoad(dir)!.Bed);
        }
        finally { Directory.Delete(dir, true); }
    }
}
