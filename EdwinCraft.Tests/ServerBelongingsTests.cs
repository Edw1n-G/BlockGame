using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using EdwinCraft.Networking;
using EdwinCraft.Player;
using EdwinCraft.Server;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

/// <summary>Inventory, health, bed and worn tools are kept by the server, by the player's name.</summary>
public class ServerBelongingsTests : EngineTestBase, IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("belongings-").FullName;
    void IDisposable.Dispose()
    {
        Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private Tool Pickaxe => Session.BlockRegistry.Tools.First(t => t.Uses > 100);

    private static Belongings Some(params WireStack[] stacks) => new(stacks, 2, 13, (1, 2, 3));

    [Fact]
    public void ReportsStartAfterTheServersAnswer_AndOnlyWhenSomethingChanged()
    {
        var has = Some(new WireStack(0, 1, 5));
        var restored = new List<Belongings>();
        var sent = new List<Belongings>();
        bool online = true;
        var sync = new BelongingsSync(() => has, kept => { restored.Add(kept); has = kept; }, b => { if (online) sent.Add(b); return online; });
        sync.Update(1);
        Assert.Empty(sent); // Would replace what the server has.

        var kept = Some(new WireStack(0, 1, 7));
        sync.OnAnswer(new BelongingsPacket(1, kept));
        sync.Update(1);
        Assert.Equal([kept], restored);
        Assert.Empty(sent);

        has = has with { Stacks = [new WireStack(0, 1, 8)] };
        online = false;
        sync.Update(1);
        online = true;
        sync.Update(BelongingsSync.CheckSeconds / 4); // Not yet.
        Assert.Empty(sent);
        sync.Update(1);
        sync.Update(1);
        Assert.Equal(8, Assert.Single(sent).Stacks[0].Count);
        has = has with { Health = 3 };
        sync.Exit();
        Assert.Equal(3, sent[^1].Health);
    }

    [Fact]
    public void AServerThatKnowsNothingGetsWhatTheGameHad()
    {
        var has = Some(new WireStack(0, 1, 5));
        var sent = new List<Belongings>();
        var sync = new BelongingsSync(() => has, _ => Assert.Fail("nothing to restore"), b => { sent.Add(b); return true; });
        sync.OnAnswer(new BelongingsPacket(1, null));
        sync.Update(1);
        Assert.Equal([has], sent);
    }

    [Fact]
    public void ImpossibleStacksAreNotStored()
    {
        var checkedOnes = new Belongings([new(0, 1, 5), new(1, 1, 6), new(0, 2, 1), new(2, 99, 1), new(3, 0, 4), new(4, 3, 1000), new(5, 4, 0), new(6, 5, 999)], 200, 1e9f, null,
            [new(3, 7), new(3, 9), new(99, 1), new(4, 0)]).Checked(10);
        // A stack can be split, so the same block may lie in two slots.
        Assert.Equal([new WireStack(0, 1, 5), new WireStack(1, 1, 6), new WireStack(6, 5, 999)], checkedOnes.Stacks);
        Assert.Equal([new WireWear(3, 7)], checkedOnes.Wear);
        Assert.Equal((Inventory.HotbarSlots - 1, PlayerHealth.Max), (checkedOnes.Slot, checkedOnes.Health));
    }

    [Fact]
    public void ThePlayerTakesOverAndReportsTheSame()
    {
        using var session = new EngineSession(new GameSettings());
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        var kept = new Belongings([new WireStack(3, 1, 12), new WireStack(20, 2, 499), new WireStack(21, 2, 500)], 3, 7.5f, (-5, 64, 9), [new WireWear(Pickaxe.Id, 40)]);
        player.Inventory.Add(4, 50);
        player.ToolWear.Use(Pickaxe, player.Inventory);
        player.RestoreBelongings(kept);
        Assert.True(player.CaptureBelongings().Same(kept));
        Assert.Equal(12, player.Inventory.Slots[3].Count);
        Assert.Equal(1 - 40f / Pickaxe.Uses, player.ToolWear.Left(Pickaxe), 4);
    }

    [Fact]
    public void AServerGivesBackWhatAPlayerHad_AlsoAfterARestartAndToNobodyElse()
    {
        string edits = Path.Combine(_dir, "edits.bin");
        using var owner = ClientIdentity.Create();
        using var other = ClientIdentity.Create();
        var has = new Belongings([new WireStack(0, 1, 12), new WireStack(29, 2, 4), new WireStack(30, 2, 3)], 4, 9, (1, 2, 3), [new WireWear(Pickaxe.Id, 12)]);
        for (int run = 0; run < 2; run++)
        {
            using var server = new DedicatedServer(new ServerOptions { Port = 0, EditsFile = edits, Npcs = false }, _ => { });
            Assert.True(server.Start());
            using (var client = Join(server, "Edwin", owner, out var kept))
            {
                if (run == 0) Assert.Null(kept.Belongings);
                else Assert.True(has.Same(kept.Belongings));
                client.Send(new BelongingsPacket(client.Welcome!.ConnectionGeneration, has));
                Wait(server, client, () => server.Replication.BelongingsOf(client.Welcome.PlayerId) is { } b && b.Same(has));
                // Joining again at once (a lost line) finds the same.
                using var again = Join(server, "Edwin", owner, out var after);
                Assert.True(has.Same(after.Belongings));
            }
            using (Join(server, "Anna", other, out var hers)) Assert.Null(hers.Belongings);
            server.Shutdown();
        }
        // Names of blocks, not numbers, so that a new version with more blocks still finds them.
        Assert.Contains("core:", File.ReadAllText(PlayerStore.PathFor(edits)));
    }

    [Fact]
    public void ThingsOfAMissingModStayInTheFileAndComeBackWithTheMod()
    {
        string edits = Path.Combine(_dir, "edits.bin"), players = PlayerStore.PathFor(edits);
        using var owner = ClientIdentity.Create();
        var has = new Belongings([new WireStack(0, 1, 12), new WireStack(29, 2, 4)], 4, 9, null, [new WireWear(Pickaxe.Id, 12)]);
        for (int run = 0; run < 3; run++)
        {
            using var server = new DedicatedServer(new ServerOptions { Port = 0, EditsFile = edits, Npcs = false }, _ => { });
            Assert.True(server.Start());
            using (var client = Join(server, "Edwin", owner, out var kept))
            {
                if (run > 0) Assert.True(has.Same(kept.Belongings));
                client.Send(new BelongingsPacket(client.Welcome!.ConnectionGeneration, has));
                Wait(server, client, () => server.Replication.BelongingsOf(client.Welcome.PlayerId) is { } b && b.Same(has));
            }
            server.Shutdown();
            string text = File.ReadAllText(players);
            if (run == 0) File.WriteAllText(players, text.Replace("\"Stacks\":[", "\"Stacks\":[{\"Slot\":29,\"Item\":\"x:gone\",\"Count\":3},").Replace("\"Wear\":{", "\"Wear\":{\"x:tool\":5,"));
            else Assert.True(text.Contains("x:gone") && text.Contains("x:tool"), text);
        }

        // Back with the mod, though something else lies in their slot by now: both get a slot of their own.
        var saved = new SavedBelongings([new(29, "x:a", 4)], 0, 20, null).KeepingLost(new([new(29, "x:gone", 3), new(1, "x:a", 9)], 0, 20, null), name => name == "x:a" ? (ushort)7 : null);
        Assert.Equal([new WireStack(29, 7, 4), new WireStack(9, 8, 3)], saved.ToWire(name => name == "x:a" ? (ushort)7 : (ushort)8).Stacks);
    }

    [Fact]
    public void UnknownBlocksInTheFileAreLeftOut()
    {
        var saved = JsonSerializer.Deserialize<SavedBelongings>("""{"Stacks":[{"Slot":1,"Item":"x:gone","Count":3},null,{"Slot":2,"Item":"x:a","Count":4},{"Slot":-2,"Item":"x:a","Count":4}],"Slot":99,"Health":5,"Bed":[1,2]}""")!;
        var wire = saved.ToWire(name => name == "x:a" ? (ushort)7 : null);
        Assert.True(wire.Same(new Belongings([new WireStack(2, 7, 4)], Inventory.HotbarSlots - 1, 5, null)));
        Assert.Empty(new SavedBelongings(null, 0, 20, null).ToWire(_ => 1).Stacks);
    }

    private static NetworkClient Join(DedicatedServer server, string name, ClientIdentity identity, out BelongingsPacket kept)
    {
        var client = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), server.Fingerprint, identity: identity);
        BelongingsPacket? answer = null;
        client.PacketReceived += p => answer ??= p as BelongingsPacket;
        client.Connect("127.0.0.1", server.Replication.Network.Port, name);
        Wait(server, client, () => answer != null);
        kept = answer!;
        return client;
    }

    private static void Wait(DedicatedServer server, NetworkClient client, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(watch.Elapsed.TotalSeconds < 10, client.FailureReason ?? "too slow");
            client.Update();
            server.Update(0.002);
            Thread.Sleep(2);
        }
    }
}
