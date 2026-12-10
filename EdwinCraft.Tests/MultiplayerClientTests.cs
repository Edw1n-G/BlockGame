using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics;
using EdwinCraft.Networking;
using EdwinCraft.Player;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

/// <summary>The game side of joining a server: world settings handed over and back, remote player figures.</summary>
public class MultiplayerClientTests : EngineTestBase
{
    [Fact]
    public void JoiningUsesTheServersWorldInItsOwnSaveFolderAndLeavingRestoresTheSettings()
    {
        var settings = new GameSettings { Seed = 3, Trees = true, SaveDirectory = "/tmp/single" };
        var saved = settings.Clone();
        var world = new WorldDescription(42, GameSettings.DefaultWorldtype, 50, true, false, true, false, true, 60, 12f);
        PendingJoin.ApplyWorld(settings, world, "example.org:25570");
        Assert.Equal(42, settings.Seed);
        Assert.Equal(50, settings.MapSize);
        Assert.False(settings.Trees);
        Assert.Equal(12f, settings.PlayerMoveSpeed);
        Assert.EndsWith(Path.Combine("multiplayer", "example_org_25570"), settings.SaveDirectory);
        PendingJoin.RestoreWorld(settings, saved);
        Assert.Equal(3, settings.Seed);
        Assert.True(settings.Trees);
        Assert.Equal("/tmp/single", settings.SaveDirectory);
    }

    [Fact]
    public void RemotePlayersAreDrawnWithThePlayerFigureUntilTheyLeave()
    {
        var models = CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters"))
            .Where(m => m.Key == CharacterCast.PlayerModelName).ToDictionary();
        var cast = new CharacterCast(models, Session.World, Session.BlockRegistry);
        var draws = new List<CharacterDraw>();
        cast.UpdateRemotePlayers(0.1f, [(7, new Vector3(1, 2, 3), 90, true), (8, new Vector3(5, 2, 3), 0, false)]);
        cast.FillDraws(draws, showPlayer: false, Vector3.Zero, Vector3.UnitZ);
        Assert.Equal(2, draws.Count);
        Assert.Contains(draws, d => d.Feet == new Vector3(1, 2, 3));
        cast.UpdateRemotePlayers(0.1f, [(8, new Vector3(5.5f, 2, 3), 0, true)]);
        cast.FillDraws(draws, showPlayer: false, Vector3.Zero, Vector3.UnitZ);
        Assert.Equal(new Vector3(5.5f, 2, 3), Assert.Single(draws).Feet);
    }
}
