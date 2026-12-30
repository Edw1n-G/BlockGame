using EdwinCraft.Core.Content;
using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>What a dedicated server runs: port, world and limits (from the command line).</summary>
public sealed record ServerOptions
{
    public int Port { get; init; } = NetworkOptions.DefaultPort;
    public int Seed { get; init; } = 1;
    public int MaxPlayers { get; init; } = 8;
    /// <summary>Whether a new world is a whole planet. A world that has one keeps it, see <see cref="HasPlanet"/>.</summary>
    public bool Planet { get; init; }
    /// <summary>Points along one side of the planet's map; games only take the default, smaller ones are for tests.</summary>
    public int PlanetSize { get; init; } = PlanetBuilder.DefaultSize;
    /// <summary>Whether the world is a planet, as asked for or saved.</summary>
    public bool HasPlanet => Planet || PlanetPath is { } path && File.Exists(path);
    internal string? PlanetPath => EditsFile is { } file ? ServerPlanet.PathFor(file) : null;
    /// <summary>
    /// Chunks from the middle of the world to its border. Saved edits do not name the size they were made on, so every
    /// server world without a planet keeps the one servers always had.
    /// </summary>
    public int MapSize => HasPlanet ? PlanetStore.MapSize : GameSettings.LegacyMapSize;
    /// <summary>Bot clients started in this process that walk around (for trying the server without a game).</summary>
    public int Bots { get; init; }
    /// <summary>Stop after this many seconds (0 = run until Ctrl+C); for scripts and smoke tests.</summary>
    public double Seconds { get; init; }
    /// <summary>File the block edits are kept in, with files for trees and players beside it (loaded at start, saved every minute and at shutdown); null keeps them in memory only.</summary>
    public string? EditsFile { get; init; }
    /// <summary>Whether people and animals live on this server; without, every player has their own.</summary>
    public bool Npcs { get; init; } = true;
    /// <summary>Whether only players who were here before may join.</summary>
    public bool KnownPlayersOnly { get; init; }
    /// <summary>Seconds between automatic saves of the edits.</summary>
    public double SaveSeconds { get; init; } = 60;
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
    /// <summary>The server's view of the world (generated terrain plus edits).</summary>
    public TerrainCollision Terrain => _terrain;
    private readonly List<PlayerReplicationClient> _bots = new();
    private readonly ClientIdentity _botIdentity = ClientIdentity.Create();
    private readonly Action<string> _log;
    private readonly BlockRegistry _registry;
    /// <summary>The blocks by name and id.</summary>
    public BlockRegistry Registry => _registry;
    private readonly ServerFeatures _features;
    private double _sinceSave;
    private PlayerStore _players = new();
    private readonly SharedTrunks? _trunks;
    private readonly NpcPopulation? _npcs;
    private double _sinceTrunks = TrunkSeconds;
    /// <summary>Seconds between two looks for trees around everyone who moves.</summary>
    private const double TrunkSeconds = 0.5;

    /// <summary>
    /// Loads or makes the world. Worlds are round, so <see cref="WorldWrap"/> has to be configured for
    /// <see cref="ServerOptions.MapSize"/> before; it is process-wide, so that is up to the program. Without it a player
    /// falls out of the world at the border, and a planet refuses to start.
    /// </summary>
    public DedicatedServer(ServerOptions options, Action<string>? log = null)
    {
        _log = log ?? Console.WriteLine;
        Options = options;
        _features = new ServerFeatures(_log);
        var settings = new GameSettings { Seed = options.Seed, MapSize = options.MapSize, PlanetMap = options.HasPlanet };
        ServerPlanet? planet = null;
        if (settings.PlanetMap)
        {
            if (WorldWrap.PeriodChunks != WorldWrap.PeriodForMapSize(settings.MapSize)) throw new InvalidOperationException("a planet needs WorldWrap");
            settings.Worldtype = settings.BuiltInWorldtype;
            planet = ServerPlanet.LoadOrMake(options.PlanetPath, options.Seed, options.PlanetSize, _log);
        }
        // The job threads only work out trees.
        _session = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance, settings: settings, startJobScheduler: true, planet: planet?.Atlas));
        var registry = _session.BlockRegistry;
        _terrain = new TerrainCollision(_session.TerrainGenerator, registry);
        if (settings is { Trees: true, NaturalTrees: true })
        {
            var species = TreeSpecies.LoadAll();
            _trunks = new SharedTrunks(_session.JobScheduler, new VegetationGenerator(_session.TerrainGenerator, species), species,
                _session.TerrainGenerator.Biomes.At, _terrain.IsSolidBlock);
            _terrain.ExtraSolid = _trunks.IsTrunkCell;
        }
        var generator = _session.TerrainGenerator;
        var (startX, startY, startZ) = planet == null ? (0, 100, 0) : generator.StartOn(planet.Atlas);
        // From a little above the ground: houses and half blocks may stand on it.
        int surface = (planet == null ? _terrain.SurfaceY(0, 0) : _terrain.SurfaceY(startX, startZ, startY + 24, startY - 24)) ?? startY + 1;
        var spawnFeet = new Vector3(startX + 0.5f, surface + 0.01f, startZ + 0.5f);
        SpawnFeet = spawnFeet;
        var world = new WorldDescription(settings.Seed, settings.Worldtype, settings.MapSize, settings.WrapWorld, settings.Trees, settings.Caves,
            settings.Biomes, settings.Water, PlayerSimulation.TickRate, settings.PlayerMoveSpeed);
        var network = new NetworkOptions { Port = options.Port, MaxPlayers = options.MaxPlayers };
        Fingerprint = BlockManifest.From(registry).Fingerprint;
        Replication = new PlayerReplicationServer(new NetworkServer(new LiteNetTransport(network, _log), network, Fingerprint, world, mods: ContentFolders.Mods.SharedMods, planet: planet?.File),
            new PlayerSimulation(_terrain.IsSolid, _terrain.IsFluid, settings.PlayerMoveSpeed, _terrain.ShapeAt, generator.Current is null ? null : generator.CurrentAt),
            _ => new PlayerSimState(spawnFeet, 0, false, 0, 0, true));
        Replication.EnableBlocks(_terrain.GetBlock, _terrain.SetBlock, registry.BlockCount, registry.CanStand);
        Replication.EnableSlowChanges(registry, _terrain.GetBlock);
        Replication.EnableFluids(registry, _terrain.GetBlock);
        ushort bed = registry.GetRoleBlock(BlockRoles.Bed);
        Replication.IsBed = (x, y, z) => bed != 0 && _terrain.GetBlock(x, y, z) == bed;
        if (registry.GetRoleBlock(BlockRoles.Chest) is var chest and not 0)
        {
            var structures = _session.TerrainGenerator.Structures;
            Replication.EnableChests(new Chests((x, y, z) => structures?.LootAt(x, y, z, chest), registry.ItemRules), _terrain.GetBlock, chest, registry.BlockCount,
                (registry.GetRoleBlock(BlockRoles.Furnace), registry.GetRoleBlock(BlockRoles.FurnaceLit)), Smelting.Load(registry));
        }
        _registry = registry;
        var saved = options.EditsFile is { } edits ? ClockStore.Load(ClockStore.PathFor(edits)) : null;
        _worldClock = new WorldClock(settings, saved?.TimeOfDay ?? DayCycle.StartTime, saved?.WeatherSeconds ?? 0);
        _weather = new LocalWeather(_worldClock, planet == null ? null : new PlanetWeather(planet.Atlas));
        Replication.EnableClock(_worldClock, settings.DayLengthSeconds);
        if (options.Npcs)
        {
            Replication.EnableNpcs(_npcs = CreateNpcs(settings), _registry.IsFodder, id => _registry.GetBlockName(id));
            _npcs.Fields = FieldWork.In(_registry, _terrain.GetBlock, (x, y, z, plant) =>
            {
                Replication.Blocks!.Change(new BlockChange(x, y, z, plant));
                Replication.SlowChanges!.Notice(x, y, z, plant);
            });
            _npcs.Lay = (x, y, z, name) =>
            {
                if (_terrain.GetBlock(x, y, z) != 0 || !_registry.TryGetBlockId(name, out ushort laid)) return false;
                Replication.Blocks!.Change(new BlockChange(x, y, z, laid));
                return true;
            };
        }
        if (_trunks is { } trunks)
            Replication.Trees.Kept += trunks.Apply;
        Replication.Network.PlayerJoined += p => _log($"[Server] {p.Name} joined as player {p.PlayerId}.");
        Replication.Network.JoinRejected += why => _log($"[Server] Join rejected: {why}");
        Replication.Network.PlayerLeft += (p, cause) => _log($"[Server] {p.Name} left ({cause}).");
        Replication.Chat.Said += (name, text) => _log($"[Chat] {name}: {text}");
        Replication.StartOf = StartOf;
        Replication.Belongings = player => _players.BelongingsOf(player.Name)?.ToWire(name => _registry.TryGetBlockId(name, out ushort id) ? id : null);
        Replication.PlayerLeaving += Remember;
        KnownPlayersOnly = options.KnownPlayersOnly;
        Replication.Network.Refuses = (name, key) => key == _botIdentity.Id ? null
            : !_players.MayUse(name, key) ? RejectReason.NameTaken
            : KnownPlayersOnly && !_players.Knows(name) ? RejectReason.NotInvited : null;
    }

    // The same rules as in a local game (CharacterCast), on the server's own terrain and clocks.
    private NpcPopulation CreateNpcs(GameSettings settings)
    {
        var biomes = _session.TerrainGenerator.Biomes;
        ushort leaves = _registry.GetRoleBlock(BlockRoles.Leaves);
        return new NpcPopulation(CharacterModel.NpcKinds(CharacterModel.LoadContent()), _terrain.IsSolid, _terrain.IsFluid,
            (x, y, z) => _terrain.IsSolid(x, y, z) && (leaves == 0 || _terrain.GetBlock(x, y, z) != leaves),
            biomeAt: settings.Biomes ? biomes.At : null,
            isNight: () => DayCycle.Nightness(_worldClock.Daylight) > 0.5f,
            housesNear: _session.TerrainGenerator.Structures is { } structures ? structures.ResidencesNear : null,
            badWeather: place => _weather.RainAt(place) > LocalWeather.Noticed && biomes.PrecipitationAt(place) != PrecipitationKind.None,
            isSolidForPeople: (x, y, z) => _terrain.IsSolid(x, y, z) && !_registry.IsDoor(_terrain.GetBlock(x, y, z)),
            shapeAt: _terrain.ShapeAt, timeOfDay: () => _worldClock.TimeOfDay,
            valuesAt: biomes.Climate is { } climate ? climate.ValuesAt : null);
    }

    public ServerOptions Options { get; }
    public PlayerReplicationServer Replication { get; }
    public ulong Fingerprint { get; }
    /// <summary>What the residents of villages do with their fields; null without NPCs.</summary>
    public FieldWork? Fields => _npcs?.Fields;
    public Vector3 SpawnFeet { get; }
    public IReadOnlyList<PlayerReplicationClient> Bots => _bots;

    public bool Start()
    {
        if (Options.EditsFile is { } file)
        {
            try
            {
                var edits = EditStore.Load(file, name => _registry.TryGetBlockId(name, out ushort id) ? id : null, _registry.GetRoleBlock(BlockRoles.Placeholder), _lostBlocks);
                Replication.Blocks!.Restore(edits);
                SlowChangeStore.Load(GrowingPathFor(file), Replication.SlowChanges!);
                var (treeEvents, picked, ages) = TreeStore.Load(TreeStore.PathFor(file));
                Replication.Trees.Restore(treeEvents);
                Replication.Trees.RestorePicked(picked);
                Replication.Trees.RestoreAges(ages);
                if (Replication.Chests is { } chests)
                {
                    ChestStore.Load(ChestsPathFor(file), chests.Chests, _registry);
                    if (chests.Furnaces is { } furnaces) FurnaceStore.Load(FurnacesPathFor(file), furnaces, _registry);
                }
                _npcs?.RestoreTame(AnimalStore.Load(AnimalsPathFor(file)));
                _players = PlayerStore.Load(PlayerStore.PathFor(file));
                _log($"[Server] Loaded {edits.Count} edited blocks from {file}, {Replication.Trees.Count} tree changes and {_players.Count} players.");
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                _log($"[Server] Could not load {file}: {e.Message}");
                return false;
            }
        }
        if (!Replication.Network.Start())
        {
            _log($"[Server] Could not listen on UDP port {Options.Port}.");
            return false;
        }
        _log($"[Server] Listening on UDP port {Replication.Network.Port} (all IPv4 addresses), seed {Options.Seed}, spawn {SpawnFeet}, up to {Options.MaxPlayers} players, content {Fingerprint:x16}.");
        _log($"[Server] Players join with <address>:{Replication.Network.Port}. Forwarded ports must be UDP and point to this port (--port N to change it).");
        for (int i = 0; i < Options.Bots; i++)
        {
            var bot = new PlayerReplicationClient(new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), Fingerprint, identity: _botIdentity, mods: ContentFolders.Mods.SharedMods),
                _terrain.IsSolid, _terrain.IsFluid, shapeAt: _terrain.ShapeAt, current: _session.TerrainGenerator.Current is null ? null : _session.TerrainGenerator.CurrentAt);
            bot.Network.HasPlanet = _ => true;
            bot.Network.Connect("127.0.0.1", Replication.Network.Port, $"Bot{i + 1}");
            _bots.Add(bot);
        }
        _features.Start(this, ContentFolders.Mods);
        return true;
    }

    private readonly WorldClock _worldClock;
    private readonly LocalWeather _weather;
    /// <summary>The weather at every place of this server's world.</summary>
    public LocalWeather Weather => _weather;
    // Blocks of mods that are gone, for saving them under their names.
    private readonly Dictionary<(int X, int Y, int Z), string> _lostBlocks = [];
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
        PrepareTrunks(seconds);
        Replication.Update(seconds);
        _features.Update(seconds);
        _sinceSave += seconds;
        if (Options.SaveSeconds > 0 && _sinceSave >= Options.SaveSeconds) SaveEdits();
    }

    private void PrepareTrunks(double seconds)
    {
        _trunks?.Advance(seconds);
        if (_trunks == null || (_sinceTrunks += seconds) < TrunkSeconds) return;
        _sinceTrunks = 0;
        _trunks.Bodies = Replication.Network.Players.Count() + (_npcs?.Npcs.Count ?? 0);
        foreach (var player in Replication.Network.Players)
            if (Replication.Players.StateOf(player.PlayerId) is { } state) _trunks.Prepare(state.Feet);
        foreach (var npc in _npcs?.Npcs ?? []) _trunks.Prepare(npc.Body.Position);
    }

    /// <summary>Writes the edits and the clocks to <see cref="ServerOptions.EditsFile"/> (if set); logs and returns false instead of throwing.</summary>
    public bool SaveEdits()
    {
        _sinceSave = 0;
        if (Options.EditsFile is not { } file || Replication.Blocks is not { } blocks) return false;
        try
        {
            SaveTreesAndPlayers(file);
            ushort placeholder = _registry.GetRoleBlock(BlockRoles.Placeholder);
            EditStore.Save(file, blocks.Edits, e => e.Block == placeholder && _lostBlocks.TryGetValue((e.X, e.Y, e.Z), out string? lost) ? lost : _registry.GetBlockName(e.Block));
            ClockStore.Save(ClockStore.PathFor(file), _worldClock.TimeOfDay, _worldClock.WeatherSeconds);
            _features.Save(file);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log($"[Server] Could not save {file}: {e.Message}");
            return false;
        }
    }

    /// <summary>A returning player goes on where they were.</summary>
    private PlayerSimState? StartOf(ConnectedPlayer player)
    {
        if (_players.Find(player.Name) is not { } state) return null;
        if (!state.Walking) return state;
        // Someone may have built there meanwhile: up to the next free place.
        int x = (int)MathF.Floor(state.Feet.X), y = (int)MathF.Floor(state.Feet.Y + 0.01f), z = (int)MathF.Floor(state.Feet.Z);
        for (int up = 0; up <= MaxLift; up++)
        {
            if (_terrain.IsSolid(x, y + up, z) || _terrain.IsSolid(x, y + up + 1, z)) continue;
            return up == 0 ? state : state with { Feet = new Vector3(x + 0.5f, y + up + 0.01f, z + 0.5f) };
        }
        return null;
    }

    private const int MaxLift = 64;

    /// <summary>Writes a line to the server's log.</summary>
    public void Log(string text) => _log(text);

    /// <summary>Whether only players who were here before may join (their names are proven, so nobody else can pass as them).</summary>
    public bool KnownPlayersOnly { get; set; }

    /// <summary>Ends a player's connection; false when nobody here has the name.</summary>
    public bool Kick(string name)
    {
        if (Replication.Network.Players.FirstOrDefault(p => PlayerNames.Same(p.Name, name)) is not { } player) return false;
        Replication.Network.Kick(player, GoodbyeReason.SentAway, "the server sent you away");
        return true;
    }

    /// <summary>Ends a player's connection if there is one and deletes their name, place and belongings; false for an unknown name.</summary>
    public bool Forget(string name)
    {
        var here = Replication.Network.Players.FirstOrDefault(p => PlayerNames.Same(p.Name, name));
        if (here != null)
        {
            _forgotten.Add(here.PlayerId);
            Kick(name);
        }
        return _players.Forget(name) || here != null;
    }

    // Players who are on their way out and must not be remembered when they are gone.
    private readonly HashSet<int> _forgotten = new();

    // Bots own no names: their key is a new one every time.
    private void Remember(ConnectedPlayer player, PlayerSimState state)
    {
        if (_forgotten.Contains(player.PlayerId)) return;
        _players.Remember(player.Name, state, player.KeyId == _botIdentity.Id ? null : player.KeyId,
            Replication.BelongingsOf(player.PlayerId) is { } has ? SavedBelongings.From(has.Checked(_registry.BlockCount), _registry.GetBlockName)
                .KeepingLost(_players.BelongingsOf(player.Name), name => _registry.TryGetBlockId(name, out ushort id) ? id : null) : null);
    }

    private void RememberPlayers()
    {
        foreach (var player in Replication.Network.Players)
            if (Replication.Players.StateOf(player.PlayerId) is { } state) Remember(player, state);
    }

    /// <summary>The chest file that belongs to an edits file.</summary>
    public static string AnimalsPathFor(string editsFile) => editsFile + "." + AnimalStore.FileName;
    public static string ChestsPathFor(string editsFile) => editsFile + "." + ChestStore.FileName;

    /// <summary>The file with the fires of the furnaces that belongs to an edits file.</summary>
    public static string FurnacesPathFor(string editsFile) => editsFile + "." + FurnaceStore.FileName;

    /// <summary>The file with what grows and cooks that belongs to an edits file.</summary>
    public static string GrowingPathFor(string editsFile) => editsFile + "." + SlowChangeStore.FileName;

    /// <summary>Everything kept in files beside <paramref name="editsFile"/>.</summary>
    private void SaveTreesAndPlayers(string editsFile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(editsFile))!);
        TreeStore.Save(TreeStore.PathFor(editsFile), Replication.Trees.History, Replication.Trees.Picked, Replication.Trees.Ages);
        if (_npcs != null) AnimalStore.Save(AnimalsPathFor(editsFile), _npcs.Tame);
        if (Replication.Chests is { } chests)
        {
            ChestStore.Save(ChestsPathFor(editsFile), chests.Chests, _registry);
            if (chests.Furnaces is { } furnaces) FurnaceStore.Save(FurnacesPathFor(editsFile), furnaces, _registry);
        }
        if (Replication.SlowChanges is { } growing) SlowChangeStore.Save(GrowingPathFor(editsFile), growing);
        RememberPlayers();
        _players.Save(PlayerStore.PathFor(editsFile));
    }

    /// <summary>Runs until <paramref name="stop"/> is cancelled (or <see cref="ServerOptions.Seconds"/> passed).</summary>
    /// <param name="eachRound">Runs on the server's thread in every round of the loop (console commands).</param>
    public void Run(CancellationToken stop, Action? eachRound = null)
    {
        var watch = Stopwatch.StartNew();
        double last = 0, nextStatus = 10;
        while (!stop.IsCancellationRequested && (Options.Seconds <= 0 || watch.Elapsed.TotalSeconds < Options.Seconds))
        {
            double now = watch.Elapsed.TotalSeconds;
            Update(now - last);
            eachRound?.Invoke();
            last = now;
            if (now >= nextStatus)
            {
                nextStatus += 10;
                var players = Replication.Network.Players.ToList();
                _log($"[Server] tick {Replication.Players.Tick}, {players.Count} players: " + string.Join(", ", players.Select(p =>
                    $"{p.Name} at {Replication.Players.StateOf(p.PlayerId)?.Feet:F1}")) + $", lost commands {Replication.Players.LostCommands}, edited blocks {Replication.Blocks?.EditCount ?? 0}, NPCs {Replication.Npcs?.Count ?? 0}.");
            }
            Thread.Sleep(1);
        }
    }

    /// <summary>Says goodbye to everyone, gives the messages a moment to leave, and closes the socket.</summary>
    public void Shutdown()
    {
        foreach (var bot in _bots) bot.Network.Disconnect();
        RememberPlayers(); // Kicked players no longer count as joined, but may not have left yet either.
        foreach (var player in Replication.Network.Players.ToList()) Replication.Network.Kick(player, GoodbyeReason.Stopping, "the server is shutting down");
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 0.3)
        {
            Update(0.01);
            Thread.Sleep(10);
        }
        SaveEdits();
        _features.Stop();
        _log("[Server] Stopped.");
    }

    public void Dispose()
    {
        foreach (var bot in _bots) bot.Dispose();
        Replication.Dispose();
        _botIdentity.Dispose();
        _session.Dispose();
    }
}
