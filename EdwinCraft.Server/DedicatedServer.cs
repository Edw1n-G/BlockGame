using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>What a dedicated server runs: port, world and limits (from the command line).</summary>
public sealed record ServerOptions
{
    public int Port { get; init; } = NetworkOptions.DefaultPort;
    public int Seed { get; init; } = 1;
    public int MaxPlayers { get; init; } = 8;
    /// <summary>Bot clients started in this process that walk around (for trying the server without a game).</summary>
    public int Bots { get; init; }
    /// <summary>Stop after this many seconds (0 = run until Ctrl+C); for scripts and smoke tests.</summary>
    public double Seconds { get; init; }
}

/// <summary>
/// A headless server: generates collision from the world seed (<see cref="TerrainCollision"/>), runs
/// <see cref="PlayerReplicationServer"/> on its own 60 Hz tick and logs joins and leaves. No window, no GPU, no
/// game assembly. Block edits and chunk data are not served yet: clients generate the same terrain from the seed.
/// </summary>
public sealed class DedicatedServer : IDisposable
{
    private readonly EngineSession _session;
    private readonly TerrainCollision _terrain;
    private readonly List<PlayerReplicationClient> _bots = new();
    private readonly Action<string> _log;

    public DedicatedServer(ServerOptions options, Action<string>? log = null)
    {
        _log = log ?? Console.WriteLine;
        Options = options;
        var settings = new GameSettings { Seed = options.Seed };
        _session = new EngineSession(settings);
        var registry = _session.BlockRegistry;
        _terrain = new TerrainCollision(_session.TerrainGenerator, registry);
        var spawnFeet = new Vector3(0.5f, (_terrain.SurfaceY(0, 0) ?? 100) + 0.01f, 0.5f);
        SpawnFeet = spawnFeet;
        var world = new WorldDescription(settings.Seed, settings.Worldtype, settings.MapSize, settings.WrapWorld, settings.Trees, settings.Caves,
            settings.Biomes, settings.Water, PlayerSimulation.TickRate, settings.PlayerMoveSpeed);
        var network = new NetworkOptions { Port = options.Port, MaxPlayers = options.MaxPlayers };
        Fingerprint = BlockManifest.From(registry).Fingerprint;
        Replication = new PlayerReplicationServer(new NetworkServer(new LiteNetTransport(network), network, Fingerprint, world),
            new PlayerSimulation(_terrain.IsSolid, _terrain.IsFluid, settings.PlayerMoveSpeed),
            _ => new PlayerSimState(spawnFeet, 0, false, 0, 0, true));
        Replication.EnableBlocks(_terrain.GetBlock, _terrain.SetBlock, registry.BlockCount);
        Replication.Network.PlayerJoined += p => _log($"[Server] {p.Name} joined as player {p.PlayerId}.");
        Replication.Network.PlayerLeft += (p, cause) => _log($"[Server] {p.Name} left ({cause}).");
    }

    public ServerOptions Options { get; }
    public PlayerReplicationServer Replication { get; }
    public ulong Fingerprint { get; }
    public Vector3 SpawnFeet { get; }
    public IReadOnlyList<PlayerReplicationClient> Bots => _bots;

    public bool Start()
    {
        if (!Replication.Network.Start())
        {
            _log($"[Server] Could not listen on UDP port {Options.Port}.");
            return false;
        }
        _log($"[Server] Listening on UDP port {Replication.Network.Port}, seed {Options.Seed}, spawn {SpawnFeet}, up to {Options.MaxPlayers} players.");
        for (int i = 0; i < Options.Bots; i++)
        {
            var bot = new PlayerReplicationClient(new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), Fingerprint),
                _terrain.IsSolid, _terrain.IsFluid);
            bot.Network.Connect("127.0.0.1", Replication.Network.Port, $"Bot{i + 1}");
            _bots.Add(bot);
        }
        return true;
    }

    private double _clock;

    /// <summary>Runs <paramref name="seconds"/> of real time: bots, network and simulation ticks.</summary>
    public void Update(double seconds)
    {
        _clock += seconds;
        for (int i = 0; i < _bots.Count; i++)
        {
            // Each bot walks its own small circle (about 2.5 blocks across) near the spawn.
            float yaw = (float)((_clock * 120 + i * 90) % 360);
            _bots[i].Update(seconds, () => new PlayerReplicationClient.TickInput(new PlayerCommand(Vector3.UnitZ, yaw), 0, true));
        }
        Replication.Update(seconds);
    }

    /// <summary>Runs until <paramref name="stop"/> is cancelled (or <see cref="ServerOptions.Seconds"/> passed).</summary>
    public void Run(CancellationToken stop)
    {
        var watch = Stopwatch.StartNew();
        double last = 0, nextStatus = 10;
        while (!stop.IsCancellationRequested && (Options.Seconds <= 0 || watch.Elapsed.TotalSeconds < Options.Seconds))
        {
            double now = watch.Elapsed.TotalSeconds;
            Update(now - last);
            last = now;
            if (now >= nextStatus)
            {
                nextStatus += 10;
                var players = Replication.Network.Players.ToList();
                _log($"[Server] tick {Replication.Players.Tick}, {players.Count} players: " + string.Join(", ", players.Select(p =>
                    $"{p.Name} at {Replication.Players.StateOf(p.PlayerId)?.Feet:F1}")) + $", lost commands {Replication.Players.LostCommands}, edited blocks {Replication.Blocks?.EditCount ?? 0}.");
            }
            Thread.Sleep(1);
        }
    }

    /// <summary>Says goodbye to everyone, gives the messages a moment to leave, and closes the socket.</summary>
    public void Shutdown()
    {
        foreach (var bot in _bots) bot.Network.Disconnect();
        foreach (var player in Replication.Network.Players.ToList()) Replication.Network.Kick(player, "the server is shutting down");
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 0.3)
        {
            Update(0.01);
            Thread.Sleep(10);
        }
        _log("[Server] Stopped.");
    }

    public void Dispose()
    {
        foreach (var bot in _bots) bot.Dispose();
        Replication.Dispose();
        _session.Dispose();
    }
}
