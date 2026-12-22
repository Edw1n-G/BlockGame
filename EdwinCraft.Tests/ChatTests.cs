using EdwinCraft.Core.Content;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using EdwinCraft.Networking;
using EdwinCraft.Systems;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class ChatTests
{
    private static readonly ConnectedPlayer A = new(1, default, "A", 1), B = new(2, default, "B", 2);

    [Fact]
    public void TheServerCleansLinesAndLimitsHowManyOnePlayerSays()
    {
        var chat = new ServerChat();
        chat.Admit(A, new ChatSayPacket(1, "  Hallo\nWelt \u202eabc\u0007 "));
        chat.Admit(A, new ChatSayPacket(1, " \n "));
        chat.Admit(A, new ChatSayPacket(9, "von früher"));
        Assert.Equal([("A", "Hallo Welt abc")], chat.Drain());
        for (int i = 0; i < 10; i++) chat.Admit(A, new ChatSayPacket(1, $"{i}"));
        chat.Admit(B, new ChatSayPacket(2, "ich auch"));
        Assert.Equal(["0", "1", "2", "3", "ich auch"], chat.Drain().Select(l => l.Text));
        Assert.Equal(6, chat.Dropped);
        chat.Advance(ServerChat.SecondsPerLine);
        chat.Admit(A, new ChatSayPacket(1, "wieder"));
        chat.Admit(A, new ChatSayPacket(1, "zu viel"));
        Assert.Equal(["wieder"], chat.Drain().Select(l => l.Text));
    }

    [Fact]
    public void EveryoneGetsTheLines_AndHearsWhoIsHere()
    {
        var hub = new SimulatedNetworkTransport.Hub();
        double now = 0;
        using var server = new PlayerReplicationServer(new NetworkServer(new SimulatedNetworkTransport(hub), new NetworkOptions { Port = 0 }, 1,
                new WorldDescription(1, "graph", 100, true, true, true, true, true, 60, 10f), () => now),
            new PlayerSimulation((_, y, _) => y < 0, null, 10), _ => default);
        server.Network.Start();
        var clients = new List<NetworkClient>();
        var received = new List<List<Packet>>();
        void Pump() { for (int i = 0; i < 8; i++) { now += 0.02; server.Update(0.02); foreach (var c in clients) c.Update(); } }
        foreach (string name in new[] { "A", "B" })
        {
            var client = new NetworkClient(new SimulatedNetworkTransport(hub), new NetworkOptions(), 1, () => now);
            var mine = new List<Packet>();
            client.PacketReceived += mine.Add;
            clients.Add(client);
            received.Add(mine);
            client.Connect("localhost", 1, name);
            Pump();
        }
        clients[0].Send(new ChatSayPacket(clients[0].Welcome!.ConnectionGeneration, "Hallo"));
        server.Chat.Say("", "Neustart");
        Pump();
        foreach (var mine in received)
            Assert.Equal([("", "Neustart"), ("A", "Hallo")], mine.OfType<ChatLinePacket>().Select(l => (l.Name, l.Text)).Order());
        Assert.Equal(["A", "A,B"], received[0].OfType<PlayerListPacket>().Select(l => string.Join(",", l.Players.Select(p => p.Name))));
        clients[1].Disconnect();
        Pump();
        Assert.Equal("A", Assert.Single(received[0].OfType<PlayerListPacket>().Last().Players).Name);
        clients[0].Dispose();
    }

    [Fact]
    public void TheKeyboardBelongsToTheOpenChat_AndEnterSendsWhatWasTyped()
    {
        var input = new InputManager();
        var keyboard = new FakeKeyboard();
        input.InitializeDevices(keyboard, null);
        int maps = 0, done = 0;
        input.SetActionBindings(Actions.ToggleMinimap, () => maps++);
        var sent = new List<string>();
        var chat = new Chat(input, text => { sent.Add(text); return text != "weg"; });
        chat.Done += () => { done++; chat.Close(); };

        chat.Open();
        input.KeyDown(keyboard, Key.M, 0);
        input.KeyDown(keyboard, Key.Enter, 0);
        Assert.Empty(sent); // The text field has not had its letters yet.
        chat.Draft = " Hallo ";
        chat.AfterTyping();
        Assert.Equal(["Hallo"], sent);
        Assert.False(chat.IsOpen);

        chat.Open();
        Assert.Equal("", chat.Draft);
        chat.Draft = "doch nicht";
        input.KeyDown(keyboard, Key.Escape, 0);
        Assert.Single(sent);
        Assert.Equal((0, 2), (maps, done));
        input.KeyDown(keyboard, Key.M, 0);
        Assert.Equal(1, maps);

        chat.Open();
        chat.Draft = "weg";
        input.KeyDown(keyboard, Key.Enter, 0);
        chat.AfterTyping();
        Assert.Null(chat.Lines[^1].Name); // Says that there is no connection.
    }

    [Fact]
    public void TheChatTellsWhoComesAndGoes_AndForgetsOldLines()
    {
        UiText.Load(UiText.DefaultLanguage);
        var chat = new Chat(new InputManager(), _ => true);
        chat.OnPlayers(new PlayerListPacket(1, [(1, "A"), (2, "B")]));
        chat.OnPlayers(new PlayerListPacket(1, [(2, "B"), (3, "C")]));
        Assert.Equal(["Auf dem Server: A, B", "A ist gegangen.", "C ist jetzt da."], chat.Lines.Select(l => l.Text));
        chat.Update(3);
        for (int i = 0; i < Chat.MaxLines; i++) chat.OnLine(new ChatLinePacket(1, "B", $"{i}"));
        Assert.Equal(Chat.MaxLines, chat.Lines.Count);
        Assert.Equal(("B", "0", 0f), (chat.Lines[0].Name, chat.Lines[0].Text, chat.Lines[0].Age));
    }
}
