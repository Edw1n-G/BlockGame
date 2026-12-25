using System.Numerics;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Input;
using EdwinCraft.Player;

namespace EdwinCraft.Tests;

[Collection("ProcessWide")]
public class PlayerSaveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "edwincraft-player-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public void SaveRoundTripsAndMissingOrBrokenFilesLoadAsNull()
    {
        Assert.Null(PlayerSave.TryLoad(_root));
        var save = new PlayerSave(1.5f, 70f, -3.25f, 45f, -20f, true, "core:stone");
        Assert.True(save.TrySave(_root));
        Assert.Equal(save, PlayerSave.TryLoad(_root));
        Assert.False(File.Exists(Path.Combine(_root, PlayerSave.FileName + ".tmp")));

        var timed = save with { TimeOfDay = 1.75f };
        Assert.True(timed.TrySave(_root));
        Assert.Equal(0.75f, PlayerSave.TryLoad(_root)!.TimeOfDay);
        Assert.True(save.TrySave(_root));
        Assert.Null(PlayerSave.TryLoad(_root)!.TimeOfDay);

        // After a power failure a file can be full of zeros: the version before it counts then.
        string path = Path.Combine(_root, PlayerSave.FileName);
        File.WriteAllBytes(path, new byte[200]);
        Assert.Equal(0.75f, PlayerSave.TryLoad(_root)!.TimeOfDay);
        File.WriteAllText(path + SafeFile.BackupSuffix, "{ not json");
        Assert.Null(PlayerSave.TryLoad(_root));
    }

    [Fact]
    public void PlayerRestoresPositionViewModeAndBlock()
    {
        using var session = new EngineSession(new GameSettings { RenderDistance = 2, VerticalRenderDistance = 2, MapSize = 1000 });
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        player.Restore(new PlayerSave(40.5f, 12f, -7f, 30f, -15f, true, "core:stone"));

        Assert.Equal(new Vector3(40.5f, 12f, -7f), player.Camera.Position);
        Assert.Equal(30f, player.Camera.Yaw, 3);
        Assert.Equal(-15f, player.Camera.Pitch, 3);
        Assert.True(player.IsWalking);
        Assert.Equal(0, player.SelectedBlockId); // Walking without any stone; it is the flying player's block.

        var captured = player.CaptureSave();
        Assert.Equal(40.5f, captured.X);
        Assert.True(captured.Walking);
        Assert.Equal("core:stone", captured.SelectedBlock);
        player.ToggleWalkMode();
        Assert.Equal("core:stone", player.SelectedBlockName);
    }

    [Fact]
    public void ResettingTheWorldRemovesThePlayerState()
    {
        string world = ChunkStore.WorldDirectory(_root, 7, "tree");
        Assert.False(ChunkStore.HasSavedWorld(_root, 7, "tree"));
        Assert.True(new PlayerSave(0, 0, 0, 0, 0, false, null).TrySave(world));
        Assert.True(ChunkStore.HasSavedWorld(_root, 7, "tree"));
        Assert.True(ChunkStore.DeleteWorld(_root, 7, "tree"));
        Assert.Null(PlayerSave.TryLoad(world));
    }
}
