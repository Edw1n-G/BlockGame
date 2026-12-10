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
