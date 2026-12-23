using System.Numerics;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using EdwinCraft.Networking;
using EdwinCraft.Player;

namespace EdwinCraft.Tests;

/// <summary>Dying, coming back and staying healthy while a server moves the player.</summary>
public class ServerRespawnTests
{
    private static readonly Vector3 Spawn = new(0.5f, 0, 0.5f);

    [Fact]
    public void TheServerPutsADeadPlayerOnTheirBedOrAtTheSpawn()
    {
        var hub = new SimulatedNetworkTransport.Hub();
        double now = 0;
        var description = new WorldDescription(1, "graph", 100, true, true, true, true, true, 60, 10f);
        using var server = new PlayerReplicationServer(new NetworkServer(new SimulatedNetworkTransport(hub), new NetworkOptions { Port = 0 }, 1, description, () => now),
            new PlayerSimulation((_, y, _) => y < 0, null, 10f), _ => new PlayerSimState(Spawn, 0, true, 0, 0, true));
        server.IsBed = (x, y, z) => (x, y, z) == (30, -1, 7);
        Assert.True(server.Network.Start());
        using var client = new PlayerReplicationClient(new NetworkClient(new SimulatedNetworkTransport(hub), new NetworkOptions(), 1, () => now), (_, y, _) => y < 0);
        client.Network.Connect("localhost", 1, "A");
        void Run(double seconds)
        {
            for (double t = 0; t < seconds; t += 1 / 60.0)
            {
                now += 1 / 60.0;
                client.Update(1 / 60.0, () => new PlayerReplicationClient.TickInput(new PlayerCommand(default, 0), 0, true));
                server.Update(1 / 60.0);
            }
        }
        Vector3 Die((int, int, int)? bed)
        {
            client.Network.Send(new RespawnPacket(client.Network.Welcome!.ConnectionGeneration, bed));
            Run(0.3);
            return client.Players!.Predicted.Feet;
        }
        Run(1.5);
        byte epoch = client.Players!.Epoch;
        Assert.True(Vector3.Distance(new Vector3(30.5f, 0, 7.5f), Die((30, -1, 7))) < 0.05f);
        Assert.NotEqual(epoch, client.Players.Epoch);
        // Asking again at once does nothing.
        Assert.True(Vector3.Distance(new Vector3(30.5f, 0, 7.5f), Die(null)) < 0.05f);
        Run(1);
        Assert.True(Vector3.Distance(Spawn, Die((31, -1, 7))) < 0.05f); // no bed there
        Run(1);
        Die((30, -1, 7));
        Run(1);
        Assert.True(Vector3.Distance(Spawn, Die(null)) < 0.05f);
    }

    [Fact]
    public void AFollowingPlayerTakesFallDamageHealsAndAsksTheServerWhenDead()
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        using var player = new PlayerCharacter(new Vector3(0, 90, 0), new InputManager(), session.World, session.Physics);
        player.ToggleWalkMode();
        var asked = new List<(int, int, int)?>();
        int respawned = 0;
        player.RespawnOnServer = asked.Add;
        player.Respawned += () => respawned++;
        player.SleepIn(1, 2, 3);
        void Follow(float y, bool onGround, bool moved = false, float seconds = 0.1f) =>
            player.Follow(new PlayerSimState(new Vector3(5, y, 5), 0, onGround, 0, 0, true), new Vector3(5, y, 5), seconds, moved);

        Follow(20, true);
        Follow(20, false);
        Follow(10, true);
        Assert.Equal(PlayerHealth.Max - 7, player.Health.Health);
        // The body is where the server has the player, so nobody builds into themselves.
        Assert.Equal(new Vector3(5, 10, 5), player.Body!.Position);
        Assert.Equal(new Vector3(5, 10 + PlayerBody.EyeHeight, 5), player.Camera.Position);
        for (int i = 0; i < 90; i++) Follow(10, true);
        Assert.True(player.Health.Health > PlayerHealth.Max - 7);

        // Killed by punches while in the air: asks for the bed, and the way there is no fall.
        Follow(100, false);
        player.Health.TakeDamage(100);
        Follow(100, false);
        Assert.Equal([(1, 2, 3)], asked);
        Assert.Equal(1, respawned);
        Follow(100, false);
        Follow(3, false, moved: true);
        Follow(3, true);
        Assert.Equal(PlayerHealth.Max, player.Health.Health);
        Assert.Single(asked);
        Assert.True(player.IsWalking);
        Assert.Equal((1, 2, 3), player.Bed);
    }

    [Fact]
    public void TheDeadWaitUntilTheyWakeUp()
    {
        using var session = new EngineSession(new GameSettings());
        using var scope = session.Activate();
        using var player = new PlayerCharacter(new Vector3(0, 90, 0), new InputManager(), session.World, session.Physics);
        player.ToggleWalkMode();
        int died = 0, respawned = 0;
        player.Died = () => died++;
        player.Respawned += () => respawned++;
        player.Health.TakeDamage(100);
        for (int i = 0; i < 3; i++) player.Follow(new PlayerSimState(new Vector3(5, 10, 5), 0, true, 0, 0, true), new Vector3(5, 10, 5), 0.1f, false);
        Assert.Equal((1, 0, true), (died, respawned, player.Health.IsDead));
        player.Respawn();
        Assert.Equal((1, 1, false), (died, respawned, player.Health.IsDead));
    }
}
