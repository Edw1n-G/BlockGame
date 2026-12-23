using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.Player;
using EdwinCraft.Networking;
using EdwinCraft.Server;

namespace EdwinCraft.Tests;

/// <summary>NPCs that a server moves for all players.</summary>
public class SharedNpcTests
{
    private static CharacterModel Kind(string name, string npc = "{}") => CharacterModel.Parse(
        $$"""{ "npc": {{npc}}, "parts": [ { "name": "body", "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 1.6, 0.2] } ] } ] }""", name);

    private static bool Floor(int x, int y, int z) => y < 0;
    private static bool Dry(int x, int y, int z) => false;

    private static NpcPopulation Population(params CharacterModel[] kinds) => new(kinds, Floor, Dry, Floor, new Random(5));
    private static ConnectedPlayer Player(int id) => new(id, new PeerHandle(id), $"p{id}", 7);

    private static (ServerNpcs Npcs, ServerPlayers Players, ServerCombat Combat, ConnectedPlayer[] Joined) Server(NpcPopulation population, params Vector3[] feet)
    {
        var players = new ServerPlayers(new PlayerSimulation(Floor, null, 10f), id => new PlayerSimState(feet[id - 1], 0, true, 0, 0, true));
        var joined = feet.Select((_, i) => Player(i + 1)).ToArray();
        foreach (var player in joined) players.Add(player);
        var combat = new ServerCombat(players);
        return (new ServerNpcs(population, players, combat), players, combat, joined);
    }

    [Fact]
    public void EveryPlayerHasNpcsAroundThemAndNeighboursShareTheirs()
    {
        static int Near(NpcPopulation p, float x) => p.Npcs.Count(n => MathF.Abs(n.Body.Position.X - x) < NpcPopulation.DespawnDistance);
        var population = Population(Kind("villager"));
        Vector3[] players = [Vector3.Zero, new(3, 0, 0), new(1000, 0, 0)];
        for (int i = 0; i < 30; i++) population.Update(1, players);
        Assert.Equal(NpcPopulation.DefaultMaxCount, Near(population, 0));
        Assert.Equal(NpcPopulation.DefaultMaxCount, Near(population, 1000));
        population.Update(1, players[..2]);
        Assert.Equal(NpcPopulation.DefaultMaxCount, population.Npcs.Count);
        population.Update(1, []);
        Assert.Empty(population.Npcs);
    }

    [Fact]
    public void NeighboursSeeTheSameNpcsAndFarPlayersNone()
    {
        var population = Population(Kind("villager"));
        var (npcs, _, _, joined) = Server(population, Vector3.Zero, new Vector3(3, 0, 0), new Vector3(1000, 0, 0));
        for (int i = 0; i < 60 * 20; i++) npcs.Advance(1 / 60.0, joined[..2]);
        var seen = npcs.SnapshotFor(joined[0]).Npcs;
        Assert.Equal(NpcPopulation.DefaultMaxCount, seen.Count);
        Assert.Equal(seen, npcs.SnapshotFor(joined[1]).Npcs);
        Assert.Empty(npcs.SnapshotFor(joined[2]).Npcs);
        Assert.Equal(["villager"], npcs.KindsFor(joined[0]).Names);
    }

    [Fact]
    public void ACrowdStillFitsOneDatagram()
    {
        var population = Population(Kind("villager"));
        population.MaxCount = 100;
        var (npcs, _, _, joined) = Server(population, Vector3.Zero);
        for (int i = 0; i < 200; i++) npcs.Advance(1, joined);
        Assert.Equal(100, npcs.Count);
        var packet = npcs.SnapshotFor(joined[0]);
        Assert.Equal(Protocol.MaxNpcsPerSnapshot, packet.Npcs.Count);
        // LiteNetLib starts with 1,024 bytes including its own header and refuses to split sequenced messages.
        Assert.InRange(PacketCodec.Encode(packet).Length, 1, 1000);
        float farthest = packet.Npcs.Max(n => new Vector2(n.Feet.X, n.Feet.Z).Length());
        Assert.True(population.Npcs.Count(n => new Vector2(n.Body.Position.X, n.Body.Position.Z).Length() < farthest - 0.01f) < Protocol.MaxNpcsPerSnapshot, "the nearest are sent");
    }

    [Fact]
    public void PunchesCountInReachAndAfterTheCooldown()
    {
        var population = Population(Kind("villager"));
        population.MaxCount = 1;
        var spawn = Vector3.Zero;
        var (npcs, players, combat, joined) = Server(population, spawn);
        while (npcs.Count == 0) npcs.Advance(1 / 60.0, joined);
        var npc = population.Npcs[0];
        npcs.Admit(joined[0], new NpcHitPacket(7, npc.Id));
        Assert.Empty(npcs.Drain()); // It appears at least 12 blocks away.

        players.Teleport(1, npc.Body.Position + new Vector3(1.5f, 0, 0));
        npcs.Admit(joined[0], new NpcHitPacket(6, npc.Id)); // Old connection.
        npcs.Admit(joined[0], new NpcHitPacket(7, npc.Id + 1)); // Nobody.
        Assert.Empty(npcs.Drain());
        npcs.Admit(joined[0], new NpcHitPacket(7, npc.Id));
        npcs.Admit(joined[0], new NpcHitPacket(7, npc.Id)); // Too soon.
        Assert.Equal([(1, npc.Id)], npcs.Drain());
        Assert.Equal(Npc.MaxHealth - 1, npc.Health);
        for (int i = 1; i < Npc.MaxHealth; i++)
        {
            combat.Advance(ServerCombat.Cooldown);
            npcs.Admit(joined[0], new NpcHitPacket(7, npc.Id));
        }
        Assert.Equal(Npc.MaxHealth - 1, npcs.Drain().Count);
        var lying = Assert.Single(npcs.SnapshotFor(joined[0]).Npcs);
        Assert.True(lying.KnockedOut);
        combat.Advance(1);
        npcs.Admit(joined[0], new NpcHitPacket(7, npc.Id));
        Assert.Empty(npcs.Drain());
    }

    private static NpcSnapshotPacket At(uint tick, params WireNpc[] npcs) => new(7, tick, npcs);
    private static WireNpc Wire(int id, float x, float yaw = 0, byte kind = 0) => new(id, kind, new Vector3(x, 0, 0), yaw, NpcAction.Walk, 5, false);

    [Fact]
    public void ClientsBlendBetweenSnapshotsAndForgetWhoIsGone()
    {
        const double delay = ClientNpcs.InterpolationDelayTicks;
        var client = new ClientNpcs();
        // Also across the wraparound of ticks, and the short way around the circle.
        client.OnPacket(At(uint.MaxValue - 2, Wire(1, 10, 0.1f), Wire(2, 0)));
        Assert.False(client.Active);
        client.OnPacket(new NpcKindsPacket(7, ["villager"]));
        Assert.True(client.Active);
        client.OnPacket(At(3, Wire(1, 11, MathF.Tau - 0.1f), Wire(2, 0), Wire(3, 0, kind: 9)));
        client.OnPacket(At(uint.MaxValue - 1, Wire(1, 99))); // Late: ignored.
        var states = client.States(3, delay - 3).ToList();
        Assert.Equal([1, 2], states.Select(s => s.Id)); // Kind 9 has no name.
        Assert.Equal(10.5f, states[0].Feet.X, 3);
        Assert.Equal(0, Npc.AngleDifference(0, states[0].Yaw), 3);
        Assert.Equal("villager", states[0].Kind);
        Assert.Equal(11, client.States(3, delay + 50).First().Feet.X, 3); // Held, not guessed.
        client.OnPacket(At(9, Wire(1, 40), Wire(3, 0)));
        Assert.Equal(40, Assert.Single(client.States(9, 0)).Feet.X, 3); // A jump does not slide.
    }

    [Fact]
    public void AFollowerStandsWhereTheServerSaysAndShowsHits()
    {
        var state = new NpcState(77, "villager", Vector3.Zero, 0, NpcAction.Walk, 5, false);
        var npc = new EntityWorld().Add(new RemoteNpc(Kind("villager"), state));
        npc.Follow(state with { Feet = new Vector3(0.1f, 0, 0), Yaw = 1 });
        npc.Tick(1 / 60f);
        Assert.Equal((0.1f, 1f), (npc.Body.Position.X, npc.Yaw));
        Assert.Equal(0.05f, npc.DrawPosition(0.5f).X, 3);
        npc.Hurt();
        npc.Follow(state with { Health = 0, KnockedOut = true });
        for (int i = 0; i < 60; i++) npc.Tick(1 / 60f);
        Assert.Equal((0f, 1f, true), (npc.HurtFlash, npc.Lying, npc.KnockedOut));

        // Milk is taken once, also while the server's older news still shows it.
        npc.Follow(state with { HasProduct = true });
        Assert.True(npc.TakeProduct());
        npc.Tick(1 / 60f);
        Assert.False(npc.TakeProduct());
    }

    [Fact]
    public void PlayersHearOnceWhoLivesWhere()
    {
        var house = new Residence(0xFEDCBA9876543210, new(5.5f, 0, 1.5f), new(5.5f, 0, 4.5f), new(5.5f, 0, 9.5f));
        var population = new NpcPopulation([Kind("cow", "{ \"animal\": true }"), Kind("villager", "{ \"resident\": true }")], Floor, Dry, Floor, new Random(5), housesNear: (_, _) => [house]);
        var (npcs, _, _, joined) = Server(population, Vector3.Zero, new Vector3(3, 0, 0));
        for (int i = 0; i < 60 * 20; i++) npcs.Advance(1 / 60.0, joined);
        var resident = population.Npcs.Single(n => n.House != null);
        Assert.True(population.Npcs.Count > 1);
        var snapshot = npcs.SnapshotFor(joined[0]);
        var homes = npcs.HomesFor(joined[0], snapshot)!;
        Assert.Equal([(resident.Id, house.Seed)], homes.Homes);
        Assert.Null(npcs.HomesFor(joined[0], snapshot));
        Assert.NotNull(npcs.HomesFor(joined[1], snapshot));
        npcs.Forget(joined[0]);
        Assert.NotNull(npcs.HomesFor(joined[0], snapshot));

        var client = new ClientNpcs();
        client.OnPacket(npcs.KindsFor(joined[0]));
        client.OnPacket(homes);
        client.OnPacket(snapshot);
        Assert.All(client.States(snapshot.ServerTick, 0), s => Assert.Equal(s.Id == resident.Id ? house.Seed : null, s.House));
    }

    [Fact]
    public void AnimalsEatFromAHandWithFoodInReach()
    {
        const ushort apple = 9, stone = 4, jug = 5;
        var population = Population(Kind("cow", """{ "animal": true, "product": { "block": "core:milk", "seconds": 1, "into": "core:jug" } }"""));
        population.MaxAnimals = 1;
        var players = new ServerPlayers(new PlayerSimulation(Floor, null, 10f), _ => new PlayerSimState(Vector3.Zero, 0, true, 0, 0, true));
        var player = Player(1);
        players.Add(player);
        var combat = new ServerCombat(players);
        var npcs = new ServerNpcs(population, players, combat, block => block == apple, block => block == jug ? "core:jug" : null);
        while (npcs.Count == 0) npcs.Advance(1 / 60.0, [player]);
        var cow = population.Npcs[0];
        bool Feeds(ushort held)
        {
            players.Admit(player, new InputBatchPacket(7, 0, [], held));
            combat.Advance(1);
            npcs.Admit(player, new NpcFeedPacket(7, cow.Id));
            return cow.IsFed;
        }
        Assert.False(Feeds(apple)); // Too far away.
        players.Teleport(1, cow.Body.Position + new Vector3(1.5f, 0, 0));
        Assert.False(Feeds(stone));
        npcs.Admit(player, new NpcFeedPacket(6, cow.Id)); // Old connection.
        Assert.False(cow.IsFed);
        Assert.True(Feeds(apple));

        // A second later everyone sees that she has milk, until a jug takes it.
        bool Milk() => npcs.SnapshotFor(player).Npcs.Single(n => n.Id == cow.Id).HasProduct;
        Assert.False(Milk());
        for (int i = 0; i < 90; i++) npcs.Advance(1 / 60.0, [player]);
        Assert.True(Milk());
        players.Teleport(1, cow.Body.Position + new Vector3(1.5f, 0, 0));
        Feeds(stone);
        Assert.True(Milk());
        Feeds(jug);
        Assert.False(Milk());
    }

    [Fact]
    public void TheDedicatedServerShowsItsNpcsToTwoPlayersAndBothHearOfAPunch()
    {
        using var server = new DedicatedServer(new ServerOptions { Port = 0, Bots = 2 }, _ => { });
        var seen = new[] { new ClientNpcs(), new ClientNpcs() };
        var hurt = new List<(int Attacker, int Npc)>();
        Assert.True(server.Start());
        for (int i = 0; i < 2; i++)
        {
            var npcs = seen[i];
            server.Bots[i].Network.PacketReceived += packet =>
            {
                npcs.OnPacket(packet);
                if (packet is NpcHurtPacket p) hurt.Add((p.AttackerId, p.NpcId));
            };
        }
        List<NpcState> States(int bot) => server.Bots[bot].Players is { NewestTick: { } tick } p ? seen[bot].States(tick, p.TicksSinceNewest).ToList() : [];
        bool SameAroundBoth() => States(0).Count >= 3 && States(0).Select(s => s.Id).Order().SequenceEqual(States(1).Select(s => s.Id).Order());

        var watch = Stopwatch.StartNew();
        double last = 0;
        void RunUntil(Func<bool> done, Action? each = null)
        {
            double until = watch.Elapsed.TotalSeconds + 20;
            while (watch.Elapsed.TotalSeconds < until && !done())
            {
                each?.Invoke();
                double now = watch.Elapsed.TotalSeconds;
                server.Update(now - last);
                last = now;
                Thread.Sleep(2);
            }
        }
        RunUntil(SameAroundBoth);
        Assert.True(SameAroundBoth(), $"{server.Replication.Npcs!.Count} NPCs on the server, seen {States(0).Count} and {States(1).Count}");

        // The first bot stands beside one of them and punches; both bots hear of it.
        var client = server.Bots[0].Network;
        double nextPunch = 0;
        RunUntil(() => hurt.Count >= 2, () =>
        {
            if (watch.Elapsed.TotalSeconds < nextPunch || States(0).FirstOrDefault(s => !s.KnockedOut) is not { Kind: not null } target) return;
            nextPunch = watch.Elapsed.TotalSeconds + 0.5;
            server.Replication.Players.Teleport(client.Welcome!.PlayerId, target.Feet + new Vector3(1, 0, 0));
            client.Send(new NpcHitPacket(client.Welcome.ConnectionGeneration, target.Id));
        });
        Assert.True(hurt.Count >= 2, $"{client.State} {client.FailureReason}");
        Assert.Equal(hurt[0], hurt[1]);
        Assert.Equal(client.Welcome!.PlayerId, hurt[0].Attacker);
        // Feeding is known to both ends of the connection, too.
        client.Send(new NpcFeedPacket(client.Welcome.ConnectionGeneration, hurt[0].Npc));
        nextPunch = watch.Elapsed.TotalSeconds + 0.3;
        RunUntil(() => watch.Elapsed.TotalSeconds > nextPunch);
        Assert.Equal(2, server.Replication.Network.Players.Count());
        server.Shutdown();
    }

    [Fact]
    public void AServerCanLeaveNpcsToThePlayers()
    {
        using var server = new DedicatedServer(new ServerOptions { Port = 0, Npcs = false }, _ => { });
        Assert.Null(server.Replication.Npcs);
    }
}
