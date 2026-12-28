using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Player;
using EdwinCraft.Networking;
using EdwinCraft.Server;

namespace EdwinCraft.Tests;

/// <summary>What a server keeps over a restart besides block edits: where players were and what happened to trees.</summary>
public class ServerMemoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("server-memory-").FullName;
    private string EditsFile => Path.Combine(_dir, "edits.bin");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly ConnectedPlayer Sender = new(1, default, "A", 1);
    private static readonly PlayerSimState At = new(new Vector3(0, 10, 0), 0, true, 0, 0, true);

    private static TreeEvent Cut(int x, uint key = 0) => new(TreeEventKind.Cut, x, 5, 0, key);
    private static TreeEvent Plant(int x, uint roll) => new(TreeEventKind.Plant, x, 5, 0, roll);

    private static TreeEvent Age(int x, uint seconds) => new(TreeEventKind.Age, x, 5, 0, seconds);
    private static TreeEvent Pick(int x, uint fruit) => new(TreeEventKind.Pick, x, 5, 0, fruit);

    private static List<TreeEvent> Send(ServerTrees trees, params TreeEvent[] events)
    {
        trees.Admit(Sender, new TreeEditsPacket(1, events));
        return trees.Drain();
    }

    [Fact]
    public void ATreePlantedAgainCanBeFelledAgain()
    {
        var trees = new ServerTrees(_ => At);
        Assert.Equal([Cut(3), Cut(4)], Send(trees, Cut(3), Cut(4)));
        Assert.Empty(Send(trees, Cut(3))); // Two players felled the same tree.
        Assert.Equal([Plant(3, 7)], Send(trees, Plant(3, 7), Plant(3, 7)));
        Assert.Equal([Cut(3)], Send(trees, Cut(3), Cut(3)));
        Assert.Empty(Send(trees, Cut(4))); // The neighbour was not planted again.
        Assert.Equal([Cut(3), Cut(4), Plant(3, 7), Cut(3)], trees.History);
    }

    [Fact]
    public void RestoredTreeChangesGoToJoinersOnly_AndStillCountAsKnown()
    {
        var trees = new ServerTrees(_ => At);
        trees.Restore([Cut(3), Plant(3, 7)]);
        Assert.Empty(trees.Drain());
        Assert.Equal([Cut(3), Plant(3, 7), Age(3, 0)], trees.Backlog(Sender).SelectMany(p => p.Events));
        Assert.Empty(Send(trees, Plant(3, 7)));
        Assert.Equal([Cut(3)], Send(trees, Cut(3)));
    }

    [Fact]
    public void JoinersHearHowOldPlantedTreesAre_AlsoAfterARestart()
    {
        var trees = new ServerTrees(_ => At);
        Send(trees, Plant(3, 7), Plant(4, 7));
        trees.Advance(500);
        Send(trees, Cut(4), Plant(5, 7), Age(3, 9000)); // Only the server says how old a tree is.
        trees.Advance(100);
        Assert.Equal([Age(3, 600), Age(5, 100)], trees.Backlog(Sender).SelectMany(p => p.Events).Where(e => e.Kind == TreeEventKind.Age));

        var again = new ServerTrees(_ => At);
        again.Restore(trees.History);
        again.RestoreAges(trees.Ages);
        again.Advance(50);
        Assert.Equal([Age(3, 650), Age(5, 150)], again.Ages.OrderBy(e => e.X));
    }

    [Fact]
    public void PickedFruitIsBackForEveryoneAtTheSameTime_AndNeverFillsTheHistory()
    {
        var trees = new ServerTrees(_ => At);
        trees.RestorePicked([(Pick(5, 1), 100)]);
        Assert.Equal([Pick(3, 9)], Send(trees, Pick(3, 9), Pick(3, 9), Pick(5, 1)));
        Assert.Equal([Pick(5, 1), Pick(3, 9)], trees.Backlog(Sender).SelectMany(p => p.Events));
        Assert.Empty(Send(trees, Pick(3, 9) with { Kind = TreeEventKind.Regrow })); // Only the server says so.
        trees.Advance(101);
        Assert.Equal([Pick(5, 1) with { Kind = TreeEventKind.Regrow }], trees.Drain());
        Assert.Equal([(Pick(3, 9), Core.Vegetation.Forest.FruitSeconds - 101)], trees.Picked);
        trees.Advance(Core.Vegetation.Forest.FruitSeconds);
        Assert.Equal([Pick(3, 9) with { Kind = TreeEventKind.Regrow }], trees.Drain());
        Assert.Equal([Pick(3, 9)], Send(trees, Pick(3, 9)));
        Assert.Empty(trees.History);
    }

    [Fact]
    public void ATreeFileWithoutFruitIsStillRead()
    {
        string path = TreeStore.PathFor(EditsFile);
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write(0x45455254u); w.Write(1); w.Write(1);
            w.Write((byte)TreeEventKind.Cut); w.Write(3); w.Write(5); w.Write(0); w.Write(8u);
        }
        var (events, picked, ages) = TreeStore.Load(path);
        Assert.Equal([Cut(3, 8)], events);
        Assert.Empty(picked);
        Assert.Empty(ages);
    }

    [Fact]
    public void TreeStoreRoundTrips_AndRefusesABrokenFile()
    {
        string path = TreeStore.PathFor(EditsFile);
        Assert.Empty(TreeStore.Load(path).Events);
        TreeEvent[] events = [Cut(-3, uint.MaxValue), Plant(4, 9)];
        (TreeEvent, float)[] picked = [(Pick(4, 11), 12.5f)];
        TreeEvent[] ages = [new(TreeEventKind.Age, 4, 5, 0, 77)];
        TreeStore.Save(path, events, picked, ages);
        Assert.Equal(events, TreeStore.Load(path).Events);
        Assert.Equal(picked, TreeStore.Load(path).Picked);
        Assert.Equal(ages, TreeStore.Load(path).Ages);
        File.WriteAllBytes(path, File.ReadAllBytes(path)[..^3]);
        Assert.Throws<InvalidDataException>(() => TreeStore.Load(path));
        // The server does not start and overwrite it.
        using var server = new DedicatedServer(new ServerOptions { Port = 0, EditsFile = EditsFile }, _ => { });
        Assert.False(server.Start());
    }

    [Fact]
    public void PlayerStoreRoundTrips_ForgetsTheLongestAway_AndDoesNotStartOverWithABrokenFile()
    {
        string path = PlayerStore.PathFor(EditsFile);
        var store = new PlayerStore();
        store.Remember("Ä \"x\"", At with { Feet = new Vector3(1.5f, -2, 3), Walking = false, VerticalVelocity = -9 });
        store.Remember("B", At);
        store.Save(path);
        var loaded = PlayerStore.Load(path);
        Assert.Equal(new PlayerSimState(new Vector3(1.5f, -2, 3), 0, false, 0, 0, false), loaded.Find("Ä \"x\""));
        Assert.NotNull(loaded.Find("b"));
        Assert.Null(loaded.Find("C"));

        loaded.Remember("Ä \"x\"", At); // Seen again, so B is away longest now.
        for (int i = 0; i < PlayerStore.MaxPlayers - 1; i++) loaded.Remember($"P{i}", At);
        Assert.Equal(PlayerStore.MaxPlayers, loaded.Count);
        Assert.Null(loaded.Find("B"));
        Assert.NotNull(loaded.Find("Ä \"x\""));

        foreach (string broken in new[] { "null", "[null]", "[{\"Name\":\"B\",\"X\":1e30}]", "[{\"X\":1}]" })
        {
            File.WriteAllText(path, broken);
            Assert.Equal(0, PlayerStore.Load(path).Count);
        }
        foreach (string broken in new[] { "[{", "{}", "" })
        {
            File.WriteAllText(path, broken);
            Assert.Throws<InvalidDataException>(() => PlayerStore.Load(path));
        }
    }

    /// <summary>Runs a server with one bot until it has joined, then <paramref name="then"/>, then shuts it down.</summary>
    private void WithBot(Action<DedicatedServer, ConnectedPlayer> then, Action<DedicatedServer>? before = null)
    {
        using var server = new DedicatedServer(new ServerOptions { Port = 0, Bots = 1, EditsFile = EditsFile }, _ => { });
        Assert.True(server.Start());
        before?.Invoke(server);
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 10 && !server.Replication.Network.Players.Any())
        {
            server.Update(0.002);
            Thread.Sleep(2);
        }
        then(server, Assert.Single(server.Replication.Network.Players));
        server.Shutdown();
    }

    [Fact]
    public void APlayerComesBackWhereTheyWere_AndTreesStayFelled()
    {
        Vector3 place = default;
        WithBot((server, bot) =>
        {
            Assert.True(Vector3.Distance(server.Replication.Players.StateOf(bot.PlayerId)!.Value.Feet, server.SpawnFeet) < 2);
            place = new Vector3(40.5f, server.Terrain.SurfaceY(40, 40)!.Value + 0.01f, 40.5f);
            server.Replication.Players.Teleport(bot.PlayerId, place);
            server.Replication.Trees.Restore([Cut(3)]);
        });
        WithBot((server, bot) =>
        {
            Assert.True(Vector3.Distance(server.Replication.Players.StateOf(bot.PlayerId)!.Value.Feet, place) < 2);
            Assert.Equal([Cut(3)], server.Replication.Trees.History);
        });
    }

    [Fact]
    public void APlayerWhosePlaceWasBuiltOverStandsOnTop()
    {
        int top = 0;
        WithBot((_, _) => { });
        WithBot((server, bot) =>
        {
            var feet = server.Replication.Players.StateOf(bot.PlayerId)!.Value.Feet;
            Assert.InRange(feet.Y, top - 1, top + 0.5f);
            Assert.False(server.Terrain.IsSolid((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Y + 0.02f), (int)MathF.Floor(feet.Z)));
        }, server =>
        {
            // A platform four blocks thick over the whole area the bot walks in.
            int from = (int)MathF.Floor(server.SpawnFeet.Y);
            ushort stone = server.Terrain.GetBlock(0, from - 1, 0);
            top = from + 4;
            for (int x = -8; x <= 8; x++)
            for (int z = -8; z <= 8; z++)
            for (int y = from - 3; y < top; y++) server.Terrain.SetBlock(x, y, z, stone);
        });
    }
}
