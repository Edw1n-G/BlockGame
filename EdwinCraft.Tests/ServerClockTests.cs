using System.Diagnostics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Networking;
using EdwinCraft.Server;

namespace EdwinCraft.Tests;

public class ServerClockTests
{
    private const float Night = 0.95f;
    private static readonly GameSettings Rules = new() { DayNight = true, DayLengthSeconds = 1000 };
    private static readonly ConnectedPlayer A = new(1, default, "A", 11), B = new(2, default, "B", 12);

    private static ServerClock At(float time) => new(new WorldClock(Rules, time, 50), Rules.DayLengthSeconds);
    private static void Bed(ServerClock clock, ConnectedPlayer player) => clock.Sleep(player, new SleepPacket(player.ConnectionGeneration));

    [Fact]
    public void ClocksRunAndAreSentEveryFewSeconds()
    {
        var clock = At(0.5f);
        int sent = 0;
        for (int i = 0; i < 20 * 60; i++) if (clock.Advance(1 / 60.0, [A])) sent++;
        Assert.InRange(sent, 4, 5);
        var packet = clock.PacketFor(A);
        Assert.Equal(11u, packet.ConnectionGeneration);
        Assert.Equal(0.52f, packet.TimeOfDay, 3);
        Assert.Equal(70, packet.WeatherSeconds, 3);
        Assert.Equal(1000, packet.DayLengthSeconds);
    }

    [Fact]
    public void TheNightIsSkippedOnlyWhenEveryoneSleeps()
    {
        var clock = At(Night);
        clock.Advance(0.1, [A, B]);
        Bed(clock, A);
        Assert.False(clock.Advance(0.1, [A, B]));
        Assert.Equal(Night, clock.Clock.TimeOfDay, 2);
        Bed(clock, B);
        Assert.True(clock.Advance(0.1, [A, B])); // sent at once
        Assert.Equal(Core.Rules.Sleep.WakeTime, clock.Clock.TimeOfDay);
    }

    [Fact]
    public void SleepersWakeUpAgain_LeaversDoNotCount_AndDaysStay()
    {
        var late = At(Night);
        Bed(late, A);
        late.Advance(ServerClock.SleepSeconds + 1, [A, B]);
        Bed(late, B);
        late.Advance(0.1, [A, B]);
        Assert.NotEqual(Core.Rules.Sleep.WakeTime, late.Clock.TimeOfDay);

        late.Remove(A.PlayerId);
        late.Advance(0.1, [B]);
        Assert.Equal(Core.Rules.Sleep.WakeTime, late.Clock.TimeOfDay);

        var day = At(0.5f);
        Bed(day, A);
        day.Advance(0.1, [A]);
        Assert.Equal(0.5f, day.Clock.TimeOfDay, 3);
    }

    [Fact]
    public void AFollowingClockTakesTheServersPace()
    {
        var clock = new WorldClock(new GameSettings { DayNight = true, DayLengthSeconds = 100 }, 0.1f);
        clock.Follow(0.5f, 300, 1000);
        clock.Tick(10);
        Assert.Equal(0.51f, clock.TimeOfDay, 4);
        Assert.Equal(310, clock.WeatherSeconds);
    }

    [Fact]
    public void ClientsOfADedicatedServerGetItsClock_SkipTheNightTogether_AndARestartKeepsTheTime()
    {
        string edits = Path.Combine(Path.GetTempPath(), $"edits-{Guid.NewGuid():N}.bin");
        try
        {
            ClockStore.Save(ClockStore.PathFor(edits), Night, 1234);
            var options = new ServerOptions { Port = 0, EditsFile = edits };
            using (var server = new DedicatedServer(options, _ => { }))
            {
                Assert.True(server.Start());
                var clients = new List<NetworkClient>();
                var latest = new Dictionary<NetworkClient, WorldClockPacket>();
                foreach (string name in new[] { "A", "B" })
                {
                    var client = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), server.Fingerprint);
                    client.PacketReceived += p => { if (p is WorldClockPacket c) latest[client] = c; };
                    client.Connect("127.0.0.1", server.Replication.Network.Port, name);
                    clients.Add(client);
                }
                void RunUntil(Func<bool> done)
                {
                    var watch = Stopwatch.StartNew();
                    while (!done() && watch.Elapsed.TotalSeconds < 10)
                    {
                        foreach (var client in clients) client.Update();
                        server.Update(0.005);
                        Thread.Sleep(5);
                    }
                    Assert.True(done());
                }
                RunUntil(() => latest.Count == 2);
                Assert.All(latest.Values, c => Assert.InRange(c.TimeOfDay, Night, Night + 0.02f));
                Assert.All(latest.Values, c => Assert.InRange(c.WeatherSeconds, 1234, 1245));
                foreach (var client in clients) client.Send(new SleepPacket(client.Welcome!.ConnectionGeneration));
                RunUntil(() => latest.Values.All(c => c.TimeOfDay < 0.5f));
                foreach (var client in clients) client.Dispose();
                server.Shutdown();
            }
            var saved = Assert.NotNull(ClockStore.Load(ClockStore.PathFor(edits)));
            Assert.InRange(saved.TimeOfDay, Core.Rules.Sleep.WakeTime, Core.Rules.Sleep.WakeTime + 0.02f);
            File.WriteAllText(ClockStore.PathFor(edits), "{ broken");
            Assert.Null(ClockStore.Load(ClockStore.PathFor(edits)));
        }
        finally
        {
            File.Delete(edits);
            File.Delete(ClockStore.PathFor(edits));
        }
    }
}
