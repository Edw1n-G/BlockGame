using System.Numerics;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Vegetation.Growth;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

/// <summary>Server-authoritative player movement: simulation, server rules, client prediction and interpolation.</summary>
public class PlayerReplicationTests
{
    // Flat ground: every cell below y 0 is solid.
    private static bool Floor(int x, int y, int z) => y < 0;
    private static PlayerSimulation Simulation() => new(Floor, null, 10f);
    private static readonly WorldDescription World = new(1, "graph", 100, true, true, true, true, true, 60, 10f);

    private static PlayerCommand Forward(float yaw = 0, bool jump = false) => new(new Vector3(0, jump ? 1 : 0, 1), yaw);

    [Fact]
    public void TheSimulationIsReproducibleAndWalksOnTheFloor()
    {
        var start = new PlayerSimState(new Vector3(0.5f, 2, 0.5f), 0, false, 0, 0, true);
        PlayerSimState Run(PlayerSimulation sim)
        {
            var s = start;
            for (int i = 0; i < 120; i++) s = sim.Step(s, Forward(30, jump: i == 60), -10, walk: true);
            return s;
        }
        var a = Run(Simulation());
        var b = Run(Simulation());
        Assert.Equal(a, b);
        // Two seconds at walking speed after landing; feet end on the floor.
        Assert.InRange(a.Feet.Y, -0.001f, 0.001f);
        Assert.True(a.OnGround);
        Assert.InRange(new Vector2(a.Feet.X - 0.5f, a.Feet.Z - 0.5f).Length(), 8f, 10.1f);
        // Flying moves without gravity; yaw wraps; pitch is clamped.
        var flown = Simulation().Step(start, new PlayerCommand(Vector3.UnitZ, 370), 120, walk: false);
        Assert.Equal(2f, flown.Feet.Y);
        Assert.Equal(10f, flown.YawDegrees, 3);
        Assert.Equal(PlayerSimulation.MaxPitch, flown.PitchDegrees);
    }

    private static ConnectedPlayer Player(int id, uint generation = 1) => new(id, new PeerHandle(id), "p" + id, generation);
    private static InputBatchPacket Batch(uint generation, params uint[] sequences) =>
        new(generation, 0, sequences.Select(s => new WireCommand(s, Vector3.UnitZ, 0, 0, false, true)).ToArray());
    private static PlayerSimState Spawn(int _) => new(new Vector3(0.5f, 0, 0.5f), 0, true, 0, 0, true);

    [Fact]
    public void TheServerRunsOneCommandPerTickIgnoresDuplicatesAndCountsMissingOnesAsLost()
    {
        var players = new ServerPlayers(Simulation(), Spawn);
        var p = Player(1);
        players.Add(p);
        players.Step();
        Assert.Null(players.LastProcessed(1)); // No input yet: stands at the spawn.

        players.Admit(p, Batch(1, 1, 2, 3));
        players.Admit(p, Batch(1, 1, 2, 3)); // Duplicate batch.
        for (int i = 0; i < 3; i++) players.Step();
        Assert.Equal(3u, players.LastProcessed(1));
        players.Admit(p, Batch(1, 2, 3)); // Replayed old commands.
        players.Step();
        Assert.Equal(3u, players.LastProcessed(1));

        // Command 4 never arrives (the tick above already waited for it): after the grace period it is lost and 5 runs next.
        players.Admit(p, Batch(1, 5));
        for (int i = 0; i < ServerPlayers.GraceTicks; i++) players.Step();
        Assert.Equal(4u, players.LastProcessed(1));
        Assert.Equal(1, players.LostCommands);
        players.Step();
        Assert.Equal(5u, players.LastProcessed(1));

        // Another connection generation's input is ignored.
        players.Admit(p, Batch(2, 6));
        players.Step();
        Assert.Equal(5u, players.LastProcessed(1));
    }

    [Fact]
    public void ABacklogCannotSpeedAPlayerUp()
    {
        var players = new ServerPlayers(Simulation(), Spawn);
        var p = Player(1);
        players.Add(p);
        players.Admit(p, Batch(1, Enumerable.Range(1, 30).Select(i => (uint)i).ToArray()));
        // Only the newest commands wait; the rest count as lost and are never run.
        players.Step();
        Assert.Equal((uint)(30 - ServerPlayers.MaxBufferedCommands + 1), players.LastProcessed(1));
        for (int i = 0; i < 20; i++) players.Step();
        // Thirty commands sent, but only one moving tick per server tick ran: at most the buffer plus one.
        float moved = players.StateOf(1)!.Value.Feet.Z - 0.5f;
        Assert.InRange(moved, 0, (ServerPlayers.MaxBufferedCommands + 1) * PlayerMotion.WalkSpeed * PlayerSimulation.TickSeconds + 0.01f);
    }

    [Fact]
    public void TheFirstSnapshotTellsWhereThePlayerLookedWhenTheyLeft()
    {
        var client = new ClientPlayers(Simulation(), 1, 1);
        client.OnSnapshot(new PlayerSnapshotPacket(1, 10, null, [new PlayerState(1, Vector3.One, 123, -35, true, 0, true, 0)]));
        Assert.Equal((123f, -35f), (client.Predicted.YawDegrees, client.Predicted.PitchDegrees));
    }

    private static PlayerListPacket List(ConnectedPlayer to, params int[] ids) => new(to.ConnectionGeneration, ids.Select(id => (id, $"P{id}")).ToList());

    private static PlayerSnapshotPacket Next(ServerPlayers players, ConnectedPlayer viewer)
    {
        for (int t = 0; t < PlayerReplicationServer.SnapshotEveryTicks; t++) players.Step();
        return players.SnapshotFor(viewer);
    }

    [Fact]
    public void PlayersFarAwayAreToldOfLessOftenButStayUntilTheyLeave()
    {
        var players = new ServerPlayers(Simulation(), id => Spawn(id) with { Feet = new Vector3(id switch { 2 => ServerPlayers.NearDistance - 1, 3 => ServerPlayers.NearDistance + 1, _ => 0 }, 1, 0) });
        var viewer = Player(1);
        foreach (var p in new[] { viewer, Player(2), Player(3) }) players.Add(p);
        var client = new ClientPlayers(Simulation(), 1, viewer.ConnectionGeneration);
        client.OnPlayers(List(viewer, 1, 2, 3));
        int near = 0, far = 0;
        PlayerSnapshotPacket snapshot = null!;
        for (int i = 0; i < 2 * ServerPlayers.FarEvery; i++)
        {
            client.OnSnapshot(snapshot = Next(players, viewer));
            Assert.Equal(1, snapshot.Players[0].PlayerId);
            near += snapshot.Players.Count(p => p.PlayerId == 2);
            far += snapshot.Players.Count(p => p.PlayerId == 3);
        }
        Assert.Equal((2 * ServerPlayers.FarEvery, 2), (near, far));
        Assert.Equal([2, 3], client.RemotePlayers().Select(p => p.PlayerId).Order());
        client.OnPlayers(List(viewer, 1, 3));
        client.OnSnapshot(snapshot with { ServerTick = snapshot.ServerTick + 1 }); // On its way while player 2 left.
        Assert.Equal(3, Assert.Single(client.RemotePlayers()).PlayerId);
    }

    [Fact]
    public void AFullServerFitsIntoItsPacketsAndEveryoneIsSeen()
    {
        var players = new ServerPlayers(Simulation(), Spawn);
        var everyone = Enumerable.Range(1, 64).Select(id => Player(id)).ToList();
        everyone.ForEach(p => players.Add(p));
        var client = new ClientPlayers(Simulation(), 1, everyone[0].ConnectionGeneration);
        for (int i = 0; i < 3; i++)
        {
            var snapshot = Next(players, everyone[0]);
            // What LiteNetLib sends in one piece.
            Assert.InRange(PacketCodec.Encode(snapshot).Length, 0, 1000);
            client.OnSnapshot(snapshot);
        }
        Assert.Equal(63, client.RemotePlayers().Count);
    }

    [Fact]
    public void OthersSeeTheBlockInAPlayersHand()
    {
        var players = new ServerPlayers(Simulation(), Spawn);
        var (holder, viewer) = (Player(1), Player(2));
        players.Add(holder);
        players.Add(viewer);
        var client = new ClientPlayers(Simulation(), 2, viewer.ConnectionGeneration);
        players.Admit(holder, Batch(1, 1) with { Held = 7 });
        players.Step();
        client.OnSnapshot(players.SnapshotFor(viewer));
        Assert.Equal(7, Assert.Single(client.RemotePlayers()).Held);
        players.Admit(holder, Batch(1, 2)); // Put away.
        players.Step();
        client.OnSnapshot(players.SnapshotFor(viewer));
        client.AdvanceClock(1);
        Assert.Equal(0, Assert.Single(client.RemotePlayers()).Held);
        client.Held = 5;
        Assert.Equal(5, client.Predict(default, 0, true)!.Held);
    }

    [Fact]
    public void SequenceNumbersWrapAround()
    {
        Assert.True(Sequence.After(0, uint.MaxValue));
        Assert.False(Sequence.After(uint.MaxValue, 0));
        var players = new ServerPlayers(Simulation(), Spawn);
        var p = Player(1);
        players.Add(p);
        players.Admit(p, Batch(1, uint.MaxValue - 1, uint.MaxValue, 0, 1));
        for (int i = 0; i < 4; i++) players.Step();
        Assert.Equal(1u, players.LastProcessed(1));
    }

    private sealed class Net
    {
        public readonly SimulatedNetworkTransport.Hub Hub = new();
        public double Now;
        public readonly PlayerReplicationServer Server;

        public Net()
        {
            var network = new NetworkServer(new SimulatedNetworkTransport(Hub), new NetworkOptions { Port = 0 }, 1, World, () => Now, 5);
            Server = new PlayerReplicationServer(network, Simulation(), id => new PlayerSimState(new Vector3(id * 4 + 0.5f, 0, 0.5f), 0, true, 0, 0, true));
            Assert.True(network.Start());
        }

        public PlayerReplicationClient Client(string name, uint firstSequence = 1)
        {
            var client = new PlayerReplicationClient(new NetworkClient(new SimulatedNetworkTransport(Hub), new NetworkOptions(), 1, () => Now), Floor, null, firstSequence);
            client.Network.Connect("localhost", 1, name);
            return client;
        }

        // Runs real time in 1/60 s frames; both sides use the same clock.
        public void Run(double seconds, params (PlayerReplicationClient Client, Func<PlayerReplicationClient.TickInput> Input)[] clients)
        {
            const double frame = 1 / 60.0;
            for (double t = 0; t < seconds; t += frame)
            {
                Now += frame;
                foreach (var (client, input) in clients) client.Update(frame, input);
                Server.Update(frame);
            }
        }
    }

    private static Func<PlayerReplicationClient.TickInput> Walk(Vector3 axes, float yaw = 0) =>
        () => new PlayerReplicationClient.TickInput(new PlayerCommand(axes, yaw), 0, true);

    [Theory]
    [InlineData(0.0, 0.0, 1u)]
    [InlineData(0.2, 0.1, 1u)]
    [InlineData(0.1, 0.0, uint.MaxValue - 50)]
    public void PredictionConvergesWithTheServerAndTwoClientsSeeEachOther(double loss, double duplicates, uint firstSequence)
    {
        var net = new Net();
        net.Hub.LossRate = loss;
        net.Hub.DuplicateRate = duplicates;
        var a = net.Client("A", firstSequence);
        var b = net.Client("B");
        var idle = Walk(Vector3.Zero);
        net.Run(0.5, (a, idle), (b, idle));
        Assert.Equal(ClientState.Playing, a.Network.State);
        Assert.Equal(ClientState.Playing, b.Network.State);

        // A walks forward and jumps for two seconds while B stands still, then both idle until things settle.
        net.Run(2, (a, Walk(new Vector3(0, 0.3f, 1), 45)), (b, idle));
        net.Run(1, (a, idle), (b, idle));

        int idA = a.Players!.LocalPlayerId, idB = b.Players!.LocalPlayerId;
        var serverA = net.Server.Players.StateOf(idA)!.Value;
        Assert.True(Vector3.Distance(serverA.Feet, new Vector3(idA * 4 + 0.5f, 0, 0.5f)) > 3, "A did not move on the server");
        // The prediction ends where the server says.
        Assert.True(Vector3.Distance(a.Players.Predicted.Feet, serverA.Feet) < 0.01f, $"prediction {a.Players.Predicted.Feet} vs server {serverA.Feet}");
        // Only the commands still in flight wait for acknowledgment.
        Assert.InRange(a.Players.PendingCommands, 0, 12);
        // B sees A where the server has A, and A sees B standing at its spawn.
        var aSeenByB = Assert.Single(b.Players.RemotePlayers());
        Assert.Equal(idA, aSeenByB.PlayerId);
        Assert.True(Vector3.Distance(aSeenByB.Position, serverA.Feet) < 0.01f);
        var bSeenByA = Assert.Single(a.Players.RemotePlayers());
        Assert.Equal(new Vector3(idB * 4 + 0.5f, 0, 0.5f), bSeenByA.Position);
        if (loss == 0) Assert.Equal(0, net.Server.Players.LostCommands);
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(0.05, 0.03, 0.02, 5)]
    [InlineData(0.1, 0.1, 0.1, 15)] // 100 to 200 ms each way, every tenth packet lost.
    public void ABadConnectionNeitherMovesThePlayerNorStopsTheOthers(double latency, double jitter, double loss, int stops)
    {
        var net = new Net();
        (net.Hub.Now, net.Hub.Latency, net.Hub.Jitter, net.Hub.LossRate) = (() => net.Now, latency, jitter, loss);
        var a = net.Client("A");
        var b = net.Client("B");
        var walk = Walk(Vector3.UnitZ);
        net.Run(2, (a, walk), (b, Walk(Vector3.Zero)));
        int stopped = 0;
        float corrected = 0;
        var before = Assert.Single(b.Players!.RemotePlayers()).Position;
        // Less than ServerPlayers.NearDistance: farther away, the other one hears of the walker only twice a second.
        for (int frame = 0; frame < 2800; frame++)
        {
            net.Run(0.001, (a, walk), (b, Walk(Vector3.Zero)));
            corrected = MathF.Max(corrected, a.Players!.LastCorrection);
            var now = Assert.Single(b.Players.RemotePlayers()).Position;
            if (Vector3.Distance(now, before) < 0.3f * PlayerMotion.WalkSpeed * PlayerSimulation.TickSeconds) stopped++;
            before = now;
        }
        Assert.InRange(corrected, 0, 0.001f);
        Assert.InRange(stopped, 0, stops);
        // Not more behind than the connection needs.
        Assert.InRange(b.Players.InterpolationDelay, ClientPlayers.InterpolationDelayTicks, loss == 0 ? ClientPlayers.InterpolationDelayTicks : 20);
    }

    [Fact]
    public void AGameWithFewFramesPerSecondLosesHardlyAnyInputWithLostPackets()
    {
        var net = new Net();
        (net.Hub.Now, net.Hub.Latency, net.Hub.LossRate) = (() => net.Now, 0.03, 0.1);
        var a = net.Client("A");
        // 15 frames per second: every packet brings four new commands.
        for (int frame = 0; frame < 900; frame++)
        {
            a.Update(4 / 60.0, Walk(Vector3.UnitZ));
            net.Run(3.5 / 60);
        }
        // Of 3,600; only several lost packets in a row still cost some.
        Assert.InRange(net.Server.Players.LostCommands, 0, 5);
    }

    [Fact]
    public void APunchGoesThroughTheServerShovesTheTargetAndReachesEveryone()
    {
        var net = new Net();
        var a = net.Client("A");
        var b = net.Client("B");
        var idle = Walk(Vector3.Zero);
        net.Run(0.5, (a, idle), (b, idle));
        var seenByA = new List<PlayerHitPacket>();
        var seenByB = new List<PlayerHitPacket>();
        a.Network.PacketReceived += p => { if (p is PlayerHitPacket h) seenByA.Add(h); };
        b.Network.PacketReceived += p => { if (p is PlayerHitPacket h) seenByB.Add(h); };
        int idA = a.Players!.LocalPlayerId, idB = b.Players!.LocalPlayerId;
        var before = net.Server.Players.StateOf(idB)!.Value.Feet;

        a.Network.Send(new HitPacket(a.Network.Welcome!.ConnectionGeneration, idB));
        net.Run(0.5, (a, idle), (b, idle));

        var hit = Assert.Single(seenByB);
        Assert.Equal((idA, idB), (hit.AttackerId, hit.TargetId));
        Assert.Single(seenByA);
        var after = net.Server.Players.StateOf(idB)!.Value.Feet;
        // Shoved away from A (the spawns are 4 blocks apart along X).
        Assert.True(MathF.Abs(after.X - before.X) > ServerCombat.Knockback * 0.5f, $"{before} -> {after}");
        Assert.True(MathF.Sign(after.X - before.X) == MathF.Sign(before.X - net.Server.Players.StateOf(idA)!.Value.Feet.X));
    }

    [Fact]
    public void TreeChangesReachEveryoneOnceAndLateJoinersGetThem()
    {
        var net = new Net();
        var a = net.Client("A");
        var b = net.Client("B");
        var idle = Walk(Vector3.Zero);
        net.Run(0.5, (a, idle), (b, idle));
        var seenByB = new List<TreeEvent>();
        b.Network.PacketReceived += p => { if (p is TreeChangesPacket t) seenByB.AddRange(t.Events); };
        var feet = net.Server.Players.StateOf(a.Players!.LocalPlayerId)!.Value.Feet;
        int x = (int)feet.X + 3, z = (int)feet.Z;
        var cut = new TreeEvent(TreeEventKind.Cut, x, 0, z, 77);
        var far = new TreeEvent(TreeEventKind.Cut, x + 100, 0, z, 0);
        uint generation = a.Network.Welcome!.ConnectionGeneration;
        a.Network.Send(new TreeEditsPacket(generation, [cut, far, cut]));
        net.Run(0.3, (a, idle), (b, idle));
        Assert.Equal([cut], seenByB); // The far one is rejected, the repeat ignored.
        Assert.Equal(1, net.Server.Trees.Rejected);

        var c = net.Client("C");
        var seenByC = new List<TreeEvent>();
        c.Network.PacketReceived += p => { if (p is TreeChangesPacket t) seenByC.AddRange(t.Events); };
        net.Run(0.5, (a, idle), (b, idle), (c, idle));
        Assert.Equal([cut], seenByC);
    }

    [Fact]
    public void ServerPutsItsTimeOnTreeChanges_SoEveryoneSeesTheSameTree()
    {
        var net = new Net();
        var clock = new WorldClock(new GameSettings(), weatherSeconds: 5000);
        net.Server.EnableClock(clock, 600);
        net.Server.EnableTreeHistory(new TreeHistory(), clock);
        var a = net.Client("A");
        var b = net.Client("B");
        var idle = Walk(Vector3.Zero);
        net.Run(0.5, (a, idle), (b, idle));
        var seenByB = Follow(b);
        var feet = net.Server.Players.StateOf(a.Players!.LocalPlayerId)!.Value.Feet;
        int x = (int)feet.X + 3, z = (int)feet.Z;
        var plant = new TreeChange(TreeChangeKind.Plant, x, 0, z, 77, Time: 1e9);
        a.Network.Send(new TreeHistoryEditsPacket(a.Network.Welcome!.ConnectionGeneration,
            [plant, plant with { X = x + 100 }, plant, new TreeChange(TreeChangeKind.Roof, x, 0, z, Height: 3)]));
        net.Run(0.3, (a, idle), (b, idle));
        var kept = Assert.Single(seenByB.Changes); // The far one and the roof are refused, the repeat changes nothing.
        Assert.InRange(kept.Time, 5000, 5001);
        Assert.Equal(plant with { Time = kept.Time }, kept);
        Assert.Equal(2, net.Server.TreeHistory!.Rejected);

        Assert.True(net.Server.TreeHistory.Change(new TreeChange(TreeChangeKind.Roof, x, 0, z, Height: 3)));
        var c = net.Client("C");
        var seenByC = Follow(c);
        net.Run(0.5, (a, idle), (b, idle), (c, idle));
        Assert.Equal(2, seenByC.Count);
        Assert.Equal(net.Server.TreeHistory.History.Changes, seenByC.Changes);
        Assert.Equal(seenByB.Changes, seenByC.Changes);

        static TreeHistory Follow(PlayerReplicationClient client)
        {
            var history = new TreeHistory();
            client.Network.PacketReceived += p => { if (p is TreeHistoryPacket t) foreach (var change in t.Changes) history.Apply(change); };
            return history;
        }
    }

    [Fact]
    public void RemotePlayersAreInterpolatedBetweenSnapshotsAndResetOnTeleport()
    {
        var sim = Simulation();
        var client = new ClientPlayers(sim, 1, 9);
        PlayerSnapshotPacket Snap(uint tick, float x, byte epoch = 0) => new(9, tick, null,
            [new PlayerState(1, Vector3.Zero, 0, 0, true), new PlayerState(2, new Vector3(x, 0, 0), 0, 0, true, Epoch: epoch)]);
        client.OnSnapshot(Snap(100, 0));
        client.AdvanceClock(0.05);
        client.OnSnapshot(Snap(103, 3));
        client.AdvanceClock(0.05);
        client.OnSnapshot(Snap(106, 6));
        client.OnSnapshot(Snap(103, 99)); // Old snapshot: ignored.
        client.AdvanceClock(0.04);
        // The clock eased toward the newest tick; render time is InterpolationDelay behind it.
        double renderTick = 106 + client.TicksSinceNewest - client.InterpolationDelay;
        Assert.InRange(renderTick, 100.5, 105.5);
        var seen = Assert.Single(client.RemotePlayers());
        Assert.Equal((float)(renderTick - 100), seen.Position.X, 3);
        // Far ahead of the newest snapshot: hold the last position, no extrapolation.
        client.AdvanceClock(1);
        Assert.Equal(6f, Assert.Single(client.RemotePlayers()).Position.X);
        // A teleport (new epoch) drops the old samples instead of sliding across the map.
        client.OnSnapshot(Snap(109, 500, epoch: 1));
        Assert.Equal(500f, Assert.Single(client.RemotePlayers()).Position.X);
        // A player missing from a snapshot has left.
        client.OnPlayers(new PlayerListPacket(9, [(1, "A")])); // It left.
        Assert.Empty(client.RemotePlayers());
    }

    [Fact]
    public void AServerTeleportResetsThePrediction()
    {
        var net = new Net();
        var a = net.Client("A");
        net.Run(0.5, (a, Walk(Vector3.Zero)));
        int id = a.Players!.LocalPlayerId;
        net.Server.Players.Teleport(id, new Vector3(100.5f, 5, 0.5f));
        net.Run(1.5, (a, Walk(Vector3.Zero)));
        var server = net.Server.Players.StateOf(id)!.Value;
        Assert.Equal(0, server.Feet.Y, 3); // fell back to the floor
        Assert.True(Vector3.Distance(a.Players.Predicted.Feet, server.Feet) < 0.01f);
        Assert.Equal(100.5f, a.Players.Predicted.Feet.X, 3);
    }
}
