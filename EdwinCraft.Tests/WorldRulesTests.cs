using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public sealed class WorldRulesTests
{
    [Theory]
    [InlineData(Difficulty.Peaceful, 20, true)]
    [InlineData(Difficulty.Easy, 16, true)]
    [InlineData(Difficulty.Normal, 12, true)]
    [InlineData(Difficulty.Hard, 8, false)]
    public void DifficultyChangesDamageAndHealing(Difficulty difficulty, float left, bool heals)
    {
        var health = new PlayerHealth { Difficulty = difficulty };
        health.TakeDamage(8);
        Assert.Equal(left, health.Health);
        for (int i = 0; i < 200; i++) health.Update(0.1f, 0, true, false, false);
        Assert.Equal(heals && left < PlayerHealth.Max, health.Health > left);
        health.TakeDamage(2);
        float before = health.Health;
        health.Heal(1);
        Assert.Equal(MathF.Min(PlayerHealth.Max, before + 1), health.Health);
    }

    [Fact]
    public void AWorldKeepsItsRulesAndAnOldOneIsFreeAndNormal()
    {
        var settings = new GameSettings { CanFly = false, Difficulty = Difficulty.Hard };
        var manifest = WorldManifest.From(settings);
        var other = new GameSettings();
        manifest.ApplyTo(other);
        Assert.Equal((false, Difficulty.Hard), (other.CanFly, other.Difficulty));
        (manifest with { CanFly = null, Difficulty = null }).ApplyTo(other);
        Assert.Equal((true, Difficulty.Normal), (other.CanFly, other.Difficulty));
        (manifest with { Difficulty = (Difficulty)17 }).ApplyTo(other);
        Assert.Equal(Difficulty.Normal, other.Difficulty);
    }

    // Rock up to a height that depends on x, water beside it up to 5.
    private static LandingCell Cell(int x, int y, Func<int, int> rock) =>
        y < rock(x) ? LandingCell.Ground : y < 5 ? LandingCell.Water : LandingCell.Free;

    [Fact]
    public void LandingLooksDownThenUpThenAround()
    {
        Assert.True(Landing.TryFind(0, 100, 0, -50, (x, y, _) => Cell(x, y, _ => 20), out var place));
        Assert.Equal((0, 20, 0), place);
        Assert.True(Landing.TryFind(0, 10, 0, -50, (x, y, _) => Cell(x, y, _ => 20), out place));
        Assert.Equal((0, 20, 0), place);
        // The sea around the start: the nearest coast.
        Assert.True(Landing.TryFind(0, 100, 0, -50, (x, y, _) => Cell(x, y, x => x >= 10 ? 7 : 0), out place));
        Assert.Equal((12, 7), (place!.Value.X, place.Value.Y));
        // Nothing but water, and nothing at all.
        Assert.True(Landing.TryFind(0, 100, 0, -50, (x, y, _) => Cell(x, y, _ => 0), out place));
        Assert.Equal((0, 5, 0), place);
        Assert.True(Landing.TryFind(0, 100, 0, -50, (_, _, _) => LandingCell.Free, out place));
        Assert.Null(place);
        // Lava is no place to stand, and missing chunks mean waiting.
        Assert.True(Landing.TryFind(0, 100, 0, -50, (x, y, _) => y < 9 ? x < 3 ? LandingCell.Danger : LandingCell.Ground : LandingCell.Free, out place));
        Assert.Equal(4, place!.Value.X);
        Assert.False(Landing.TryFind(0, 100, 0, -50, (_, y, _) => y < 40 ? LandingCell.Unloaded : LandingCell.Free, out _));
    }

    [Fact]
    public void WithoutFlyingThePlayerWaitsForTheGroundAndStaysOnIt()
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        var input = new InputManager();
        using var player = new PlayerCharacter(new Vector3(8.5f, 12, 8.5f), input, session.World, session.Physics) { CanFly = false };
        player.Land();
        Assert.False(player.IsWalking);
        var ground = new ushort[ChunkData.BlockCount];
        Array.Fill(ground, session.BlockRegistry.GetBlockId("core:stone"));
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, -1, 0, 0)] = new ChunkData(new ChunkCoord(0, -1, 0, 0), ground);
        session.ChunkProvider.Chunkdata[new ChunkCoord(0, 0, 0, 0)] = new ChunkData(new ChunkCoord(0, 0, 0, 0));
        player.Land();
        Assert.True(player.IsWalking);
        Assert.Equal(new Vector3(8.5f, 0, 8.5f), player.Body!.Position);
        input.KeyDown(null!, Key.G, 0);
        Assert.True(player.IsWalking);
        player.CanFly = true;
        input.KeyDown(null!, Key.G, 0);
        Assert.False(player.IsWalking);
    }
}
