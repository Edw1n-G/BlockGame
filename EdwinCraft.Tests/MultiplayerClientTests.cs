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
        var settings = new GameSettings { Seed = 3, Trees = true, PlanetMap = true, SaveDirectory = "/tmp/single" };
        var saved = settings.Clone();
        var world = new WorldDescription(42, GameSettings.DefaultWorldtype, 50, true, false, true, false, true, 60, 12f);
        PendingJoin.ApplyWorld(settings, world, "example.org:25570");
        Assert.Equal(42, settings.Seed);
        Assert.Equal(50, settings.MapSize);
        Assert.False(settings.Trees);
        Assert.False(settings.PlanetMap); // Whatever this player's own next world is.
        Assert.Equal(12f, settings.PlayerMoveSpeed);
        Assert.EndsWith(Path.Combine("multiplayer", "example_org_25570"), settings.SaveDirectory);
        PendingJoin.RestoreWorld(settings, saved);
        Assert.Equal(3, settings.Seed);
        Assert.True(settings.Trees);
        Assert.True(settings.PlanetMap);
        Assert.Equal("/tmp/single", settings.SaveDirectory);
    }

    [Fact]
    public void RemotePlayersAreDrawnWithThePlayerFigureUntilTheyLeave()
    {
        var models = CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters"))
            .Where(m => m.Key == CharacterModel.PlayerName).ToDictionary();
        var cast = new CharacterCast(models, Session.World, Session.BlockRegistry);
        var draws = new List<CharacterDraw>();
        cast.UpdateRemotePlayers(0.1f, [(7, new Vector3(1, 2, 3), 90, true, 0), (8, new Vector3(5, 2, 3), 0, false, 4)]);
        cast.FillDraws(draws, showPlayer: false, Vector3.Zero, Vector3.UnitZ);
        // The own figure is there for its shadow only.
        Assert.Single(draws, d => d.Hidden);
        Assert.Equal(2, draws.Count(d => !d.Hidden));
        Assert.Contains(draws, d => d.Feet == new Vector3(1, 2, 3));
        cast.UpdateRemotePlayers(0.1f, [(8, new Vector3(5.5f, 2, 3), 0, true, 0)]);
        cast.FillDraws(draws, showPlayer: false, Vector3.Zero, Vector3.UnitZ);
        Assert.Equal(new Vector3(5.5f, 2, 3), Assert.Single(draws, d => !d.Hidden).Feet);
    }

    [Fact]
    public void AServersNpcsReplaceTheOwnOnesUntilTheConnectionEnds()
    {
        var models = CharacterModel.LoadContent();
        var cast = new CharacterCast(models, Session.World, Session.BlockRegistry);
        List<NpcState>? states = [new(5, "cow", new Vector3(1, 2, 3), 0, NpcAction.Walk, 5, false), new(6, "from_a_mod", default, 0, NpcAction.Idle, 5, false)];
        cast.ServerNpcs = () => states;
        cast.Tick(1 / 60f, Vector3.Zero, npcsEnabled: true);
        var cow = Assert.IsType<RemoteNpc>(Assert.Single(cast.Entities.All)); // No file for the other one.
        Assert.Equal(5, cow.ServerId);

        states[0] = states[0] with { Feet = new Vector3(1.05f, 2, 3) };
        cast.Tick(1 / 60f, Vector3.Zero, npcsEnabled: true);
        Assert.Same(cow, Assert.Single(cast.Entities.All));
        Assert.Equal(1.05f, cow.Body.Position.X);
        Assert.Same(cow, cast.HurtShared(5));
        Assert.Equal(1, cow.HurtFlash);
        Assert.Null(cast.HurtShared(99));

        cast.Tick(1 / 60f, Vector3.Zero, npcsEnabled: false); // Switched off in the settings.
        Assert.Empty(cast.Entities.All);
        cast.Tick(1 / 60f, Vector3.Zero, npcsEnabled: true);
        Assert.Single(cast.Entities.All);
        states = null; // Connection lost: the own population takes over.
        cast.Tick(1 / 60f, Vector3.Zero, npcsEnabled: true);
        Assert.DoesNotContain(cast.Entities.All, e => e is RemoteNpc);
    }
}
