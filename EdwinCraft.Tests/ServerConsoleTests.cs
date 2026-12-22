using System.Diagnostics;
using EdwinCraft.Networking;
using EdwinCraft.Server;

namespace EdwinCraft.Tests;

public class ServerConsoleTests : IDisposable
{
    private readonly List<string> _log = new();
    private readonly DedicatedServer _server = new(new ServerOptions { Port = 0, Npcs = false }, _ => { });
    private readonly ServerConsole _console;
    private bool _stopped;

    public ServerConsoleTests()
    {
        _console = new ServerConsole(_server, () => _stopped = true, _log.Add);
        Assert.True(_server.Start());
    }

    public void Dispose() => _server.Dispose();

    // Until the client plays, was turned away or sent away.
    private NetworkClient Join(string name, ClientIdentity identity)
    {
        var client = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), _server.Fingerprint, identity: identity);
        client.Connect("127.0.0.1", _server.Replication.Network.Port, name);
        Wait(client, () => client.State is ClientState.Playing or ClientState.Failed);
        return client;
    }

    private void Wait(NetworkClient client, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(watch.Elapsed.TotalSeconds < 10, $"too slow: {client.State}");
            client.Update();
            _server.Update(0.002);
            Thread.Sleep(2);
        }
    }

    [Fact]
    public void PlayersAreListedToldSentAwayAndForgotten()
    {
        using var a = ClientIdentity.Create();
        using var b = ClientIdentity.Create();
        _console.Execute("players");
        Assert.Equal("Nobody is here.", _log[^1]);

        using var first = Join("Anna B", a);
        var lines = new List<string>();
        first.PacketReceived += p => { if (p is ChatLinePacket { Name: "" } line) lines.Add(line.Text); };
        _console.Execute(" players ");
        Assert.StartsWith("  Anna B at 0 ", _log[^1]);
        _console.Execute("SAY  Gleich ist Pause");
        Wait(first, () => lines.Count > 0);
        Assert.Equal("Gleich ist Pause", lines[0]);

        _console.Execute("kick niemand");
        Assert.Contains("Nobody", _log[^1]);
        _console.Execute("kick anna b");
        Wait(first, () => first.State == ClientState.Disconnected && !_server.Replication.Network.Players.Any());
        Assert.Contains("sent you away", first.FailureReason);

        // The name still belongs to its owner, until it is forgotten; also when the owner is here meanwhile.
        Assert.Equal(RejectReason.NameTaken, Join("Anna B", b).Rejection);
        using var again = Join("Anna B", a);
        Assert.Equal(ClientState.Playing, again.State);
        _console.Execute("forget Anna B");
        Wait(again, () => again.State == ClientState.Disconnected && _server.Replication.Players.Count == 0);
        using var other = Join("Anna B", b);
        Assert.Equal(ClientState.Playing, other.State);
    }

    [Fact]
    public void ALockedServerLetsInOnlyWhoWasThereBefore()
    {
        using var a = ClientIdentity.Create();
        using var b = ClientIdentity.Create();
        using (var known = Join("A", a))
        {
            known.Disconnect();
            Wait(known, () => !_server.Replication.Network.Players.Any());
        }
        _console.Execute("lock");
        Assert.Equal(RejectReason.NotInvited, Join("B", b).Rejection);
        Assert.Equal(RejectReason.NameTaken, Join("A", b).Rejection);
        using var back = Join("A", a);
        Assert.Equal(ClientState.Playing, back.State);
        _console.Execute("unlock");
        using var fresh = Join("B", b);
        Assert.Equal(ClientState.Playing, fresh.State);
    }

    [Fact]
    public void TypedLinesRunOnTheServersThread_AndMistakesAreExplained()
    {
        _console.Listen(new StringReader("nonsense\nkick\n\nstop\n"));
        var watch = Stopwatch.StartNew();
        while (!_stopped && watch.Elapsed.TotalSeconds < 10)
        {
            Thread.Sleep(2);
            _console.Update();
        }
        Assert.True(_stopped);
        Assert.Equal(2, _log.Count);
        Assert.All(_log, line => Assert.Contains("help", line));
        _console.Execute("save"); // This server has no file.
        Assert.StartsWith("Not saved", _log[^1]);
    }
}
