using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Player;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

/// <summary>Punching NPCs (knockback, fleeing, knock-out) and the server's rules for punching players.</summary>
public class CombatTests
{
    private const string Body = """ "parts": [ { "name": "body", "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 1.6, 0.2] } ] } ] """;
    private static bool Floor(int x, int y, int z) => y < 0;

    private static Npc NewNpc() =>
        new(CharacterModel.Parse("{" + Body + "}", "dummy"), new Vector3(0.5f, 0, 0.5f), Floor, (_, _, _) => false, new Random(3));

    private static void Run(Npc npc, float seconds)
    {
        for (float t = 0; t < seconds; t += 0.05f) npc.Update(0.05f);
    }

    [Fact]
    public void AHitNpcIsKnockedBackFlashesAndRunsAway()
    {
        var npc = NewNpc();
        Run(npc, 0.5f);
        var start = npc.Body.Position;
        var attacker = start - new Vector3(2, 0, 0);
        Assert.True(npc.Hit(attacker, 1));
        Assert.Equal(Npc.MaxHealth - 1, npc.Health);
        Assert.Equal(1f, npc.HurtFlash);
        Run(npc, 1f);
        // Pushed and running away from the attacker (+X), flash faded.
        Assert.True(npc.Body.Position.X - start.X > 2f, $"moved {npc.Body.Position.X - start.X}");
        Assert.True(npc.HurtFlash < 0.5f);
        Assert.InRange(npc.Body.Position.Y, -0.01f, 0.01f);
    }

    [Fact]
    public void EnoughHitsKnockAnNpcOutAndItGetsUpAgain()
    {
        var npc = NewNpc();
        Run(npc, 0.2f);
        for (int i = 0; i < Npc.MaxHealth; i++)
        {
            Assert.True(npc.Hit(npc.Body.Position - Vector3.UnitZ, 1));
            Run(npc, 0.1f);
        }
        Assert.True(npc.KnockedOut);
        Assert.False(npc.Hit(npc.Body.Position - Vector3.UnitZ, 1)); // Lying NPCs are not hit again.
        Run(npc, 1f);
        Assert.True(npc.Lying > 0.9f);
        Run(npc, Npc.KnockedOutSeconds + 1);
        Assert.False(npc.KnockedOut);
        Assert.Equal(Npc.MaxHealth, npc.Health);
        Assert.Equal(0f, npc.Lying, 2);
    }

    private static PlayerSimState At(float x, float z) => new(new Vector3(x, 0, z), 0, true, 0, 0, true);

    [Fact]
    public void TheServerCountsHitsInReachAfterTheCooldownAndShovesTheTarget()
    {
        var spawns = new Dictionary<int, PlayerSimState> { [1] = At(0.5f, 0.5f), [2] = At(2.5f, 0.5f), [3] = At(20.5f, 0.5f) };
        var players = new ServerPlayers(new PlayerSimulation(Floor, null, 10f), id => spawns[id]);
        var a = new ConnectedPlayer(1, new PeerHandle(1), "a", 1);
        foreach (var p in new[] { a, new ConnectedPlayer(2, new PeerHandle(2), "b", 1), new ConnectedPlayer(3, new PeerHandle(3), "c", 1) })
            players.Add(p);
        var combat = new ServerCombat(players);

        combat.Admit(a, new HitPacket(1, 2));
        Assert.Equal([(1, 2)], combat.Drain());
        Assert.True(players.StateOf(2)!.Value.Feet.X > 2.5f + ServerCombat.Knockback * 0.5f);

        combat.Admit(a, new HitPacket(1, 2)); // Too soon.
        combat.Admit(a, new HitPacket(1, 3)); // Out of reach.
        combat.Admit(a, new HitPacket(1, 1)); // Self.
        combat.Admit(a, new HitPacket(2, 2)); // Old connection: ignored, not counted as rejected.
        Assert.Empty(combat.Drain());
        Assert.Equal(3, combat.Rejected);

        combat.Advance(ServerCombat.Cooldown);
        combat.Admit(a, new HitPacket(1, 2));
        Assert.Single(combat.Drain());
    }
}
