using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Networking;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// A server connection the start menu made, handed to the next <see cref="States.Game"/>: the welcomed client, what
/// to show for it, and the settings to put back when the game ends (joining changes seed, world and save folder).
/// </summary>
/// <param name="planet">The planet of the server's world; null when it has none.</param>
public sealed class PendingJoin(NetworkClient client, string server, GameSettings restore, PlanetAtlas? planet = null)
{
    public NetworkClient Client { get; } = client;
    public string Server { get; } = server;
    public GameSettings Restore { get; } = restore;
    public PlanetAtlas? Planet { get; } = planet;

    /// <summary>The planets that servers sent.</summary>
    public static ServerPlanets Planets => new(Path.Combine(GameSettings.DefaultSaveDirectory, "multiplayer"));

    /// <summary>
    /// Makes <paramref name="settings"/> generate the server's world (seed, graph, size, toggles, fly speed) and keeps
    /// this server's local saves in their own folder, apart from single-player worlds.
    /// </summary>
    public static void ApplyWorld(GameSettings settings, WorldDescription world, string server)
    {
        settings.Seed = world.Seed;
        settings.Worldtype = world.WorldGraph;
        settings.SetMapSize(world.MapSize);
        settings.WrapWorld = world.WrapWorld;
        settings.PlanetMap = world.Planet != null;
        settings.Trees = world.Trees;
        settings.Caves = world.Caves;
        settings.Biomes = world.Biomes;
        settings.Water = world.Water;
        settings.PlayerMoveSpeed = world.PlayerMoveSpeed;
        // Servers have no such choices yet.
        settings.CanFly = true;
        settings.Difficulty = Difficulty.Normal;
        settings.SaveDirectory = Planets.FolderOf(server, world.Planet);
    }

    /// <summary>Puts the single-player world settings back after playing on a server.</summary>
    public static void RestoreWorld(GameSettings settings, GameSettings saved)
    {
        settings.Seed = saved.Seed;
        settings.Worldtype = saved.Worldtype;
        settings.SetMapSize(saved.MapSize);
        settings.WrapWorld = saved.WrapWorld;
        settings.PlanetMap = saved.PlanetMap;
        settings.Trees = saved.Trees;
        settings.Caves = saved.Caves;
        settings.Biomes = saved.Biomes;
        settings.Water = saved.Water;
        settings.PlayerMoveSpeed = saved.PlayerMoveSpeed;
        settings.CanFly = saved.CanFly;
        settings.Difficulty = saved.Difficulty;
        settings.SaveDirectory = saved.SaveDirectory;
    }
}

/// <summary>
/// Playing on a server: the server simulates the player on its own tick, this system sends one predicted command per
/// 60 Hz tick (<see cref="PlayerReplicationClient"/>), puts the camera at the predicted eyes every frame (blended
/// between ticks) and shows the other players with the player figure and the
/// server's NPCs (<see cref="ClientNpcs"/>). Blocks the player changes (every change a
/// break or place makes through <see cref="Core.Rules.BlockRules"/>) go to the server, and the server's block changes
/// are applied here; changes for chunks that are not loaded wait until they are. When the connection ends,
/// <see cref="Lost"/> takes the game back to the menu: anything done after that would be missing on the server.
/// </summary>
public sealed class Multiplayer : IGameFeature
{
    public static int Order => 10;
    public static bool Essential => true;

    public static IGameSystem? Create(GameWorld game)
    {
        // Joined a server from the menu: the server moves the player (first, so the cameras follow this frame's position).
        if (game.Join is not { } join) return null;
        var multiplayer = new Multiplayer(join, game.Settings, game.Player, game.Movement, game.World, game.Rules, game.Characters);
        multiplayer.ClockReceived += c => game.Clock.Follow(c.TimeOfDay, c.WeatherSeconds, c.DayLengthSeconds);
        multiplayer.Lost += lost => game.Host.ReturnToMenu(lost);
        return multiplayer;
    }

    public void FillHud(HudState hud) => hud.ServerStatus = Status;

    private readonly PendingJoin _join;
    private readonly GameSettings _settings;
    private readonly PlayerReplicationClient _replication;
    private readonly PlayerCharacter _player;
    private readonly PlayerMovement _movement;
    private readonly CharacterCast? _cast;
    private readonly World _world;
    private readonly Core.Rules.BlockRules _rules;
    private readonly List<BlockChange> _outgoing = new();
    private readonly OwnEdits _ownEdits = new();
    // Server changes for cells whose chunk is not loaded yet, applied once it is.
    private readonly WaitingBlocks _waiting = new();
    private readonly ClientNpcs _npcs = new();
    private bool _synced;
    private bool _ended;

    public Multiplayer(PendingJoin join, GameSettings settings, PlayerCharacter player, PlayerMovement movement, World world, Core.Rules.BlockRules rules, CharacterCast? cast)
    {
        _join = join;
        _settings = settings;
        _player = player;
        _movement = movement;
        _cast = cast;
        _world = world;
        _rules = rules;
        _replication = new PlayerReplicationClient(join.Client, world.IsSolidForMovement, world.IsFluid, shapeAt: world.ShapeAt, current: world.Current);
        movement.NetworkDriven = true;
        rules.Changed += OnLocalChange;
        rules.FluidsFlow = false;
        player.RespawnOnServer = SendRespawn;
        join.Client.PacketReceived += OnPacket;
        if (cast != null) cast.ServerNpcs = ServerNpcs;
    }

    /// <summary>Server block changes applied so far, and ones still waiting for their chunk.</summary>
    public long BlocksApplied { get; private set; }
    public int BlocksWaiting => _waiting.Count;

    private void OnLocalChange(int x, int y, int z, ushort block)
    {
        if (_ended) return;
        // As the server names the cell in its answer.
        (x, z) = (WorldWrap.Block(x), WorldWrap.Block(z));
        _outgoing.Add(new BlockChange(x, y, z, block));
        _ownEdits.Made(x, y, z);
    }

    /// <summary>Raised when the server reports a punch: attacker id, target id, damage.</summary>
    public event Action<int, int, float>? PlayerHit;

    /// <summary>This client's player id on the server, once welcomed.</summary>
    public int? PlayerId => _replication.Network.Welcome?.PlayerId;

    /// <summary>Asks the server to count a punch on another player.</summary>
    public void SendHit(int targetId)
    {
        if (!_ended && _replication.Network.Welcome is { } welcome) _replication.Network.Send(new HitPacket(welcome.ConnectionGeneration, targetId));
    }

    /// <summary>Raised when the server reports a punch on one of its NPCs: attacker id and the NPC.</summary>
    public event Action<int, Core.Entities.Entity>? NpcHit;

    /// <summary>Asks the server to count a punch on one of its NPCs.</summary>
    public void SendNpcHit(int npcId)
    {
        if (!_ended && _replication.Network.Welcome is { } welcome) _replication.Network.Send(new NpcHitPacket(welcome.ConnectionGeneration, npcId));
    }

    /// <summary>Asks the server to feed one of its animals with the food in the hand; false once the connection ended.</summary>
    public bool SendNpcFeed(int npcId) =>
        !_ended && _replication.Network.Welcome is { } welcome && _replication.Network.Send(new NpcFeedPacket(welcome.ConnectionGeneration, npcId)) == SendResult.Sent;

    // Null while this game has to bring its own NPCs.
    private IEnumerable<Core.Characters.NpcState>? ServerNpcs()
    {
        if (_ended || !_npcs.Active) return null;
        return _replication.Players is { NewestTick: { } tick } players ? _npcs.States(tick, players.TicksSinceNewest).Select(npc => npc with { Feet = Near(npc.Feet) }) : [];
    }

    // Those across the border of a wrap-around world are beside the player, not at the other end of the map.
    private Vector3 Near(Vector3 feet) => WorldWrap.NearestImage(feet, _player.Camera.Position);

    /// <summary>Raised once when the connection ended without this player leaving.</summary>
    public event Action<LostConnection>? Lost;

    private void SendRespawn((int X, int Y, int Z)? bed)
    {
        if (_replication.Network.Welcome is { } welcome) _replication.Network.Send(new RespawnPacket(welcome.ConnectionGeneration, bed));
    }

    /// <summary>Raised for every tree change the server relays (other players' and this player's own echo).</summary>
    public event Action<TreeEvent>? TreeChanged;

    /// <summary>Tells the server about a tree this player cut or planted.</summary>
    public void SendTree(TreeEvent change)
    {
        if (!_ended && _replication.Network.Welcome is { } welcome) _replication.Network.Send(new TreeEditsPacket(welcome.ConnectionGeneration, [change]));
    }

    /// <summary>Raised when the server says what is in a chest and what this player gets from it.</summary>
    public event Action<ChestContentsPacket>? ChestAnswered;

    /// <summary>Asks the server to move blocks into (positive) or out of a chest, or only what is in it; false once the connection ended.</summary>
    public bool SendChest(int x, int y, int z, ushort block, short amount, int? slot = null) =>
        !_ended && _replication.Network.Welcome is { } welcome &&
        _replication.Network.Send(new ChestMovePacket(welcome.ConnectionGeneration, x, y, z, block, amount, (ushort)(slot ?? ChestMovePacket.AnySlot))) == SendResult.Sent;

    /// <summary>Raised once after joining, with what the server kept for this player.</summary>
    public event Action<BelongingsPacket>? BelongingsReceived;

    /// <summary>Tells the server what this player has now; false when it could not be sent.</summary>
    public bool SendBelongings(Belongings belongings) => !_ended && _replication.Network.Welcome is { } welcome &&
        _replication.Network.Send(new BelongingsPacket(welcome.ConnectionGeneration, belongings)) == SendResult.Sent;

    /// <summary>Raised for every chat line, this player's own included, and whenever someone joins or leaves.</summary>
    public event Action<ChatLinePacket>? ChatReceived;
    public event Action<PlayerListPacket>? PlayersChanged;

    /// <summary>Says something to everyone; false once the connection ended.</summary>
    public bool SendChat(string text) => !_ended && _replication.Network.Welcome is { } welcome &&
        _replication.Network.Send(new ChatSayPacket(welcome.ConnectionGeneration, text)) == SendResult.Sent;

    /// <summary>Whether the server still runs the world, also while this player has a menu open.</summary>
    public bool Connected => !_ended;

    /// <summary>Raised when the server sends its clocks: time of day, weather seconds and the length of a day.</summary>
    public event Action<WorldClockPacket>? ClockReceived;

    /// <summary>
    /// Tells the server this player went to bed and returns true; false once the connection ended, when the local clock
    /// decides again. The server skips the night when everyone sleeps.
    /// </summary>
    public bool Sleep()
    {
        if (_ended || _replication.Network.Welcome is not { } welcome) return false;
        _replication.Network.Send(new SleepPacket(welcome.ConnectionGeneration));
        return true;
    }

    /// <summary>The other players as they are shown now.</summary>
    public IEnumerable<(int Id, Vector3 Feet)> Others => _ended ? [] : _others;
    private IReadOnlyList<(int Id, Vector3 Feet)> _others = [];

    /// <summary>Whether someone else is on the server.</summary>
    public bool HasOthers => _replication.Players?.RemotePlayers().Count > 0;

    private void OnPacket(Packet packet)
    {
        if (_npcs.OnPacket(packet)) return;
        if (packet is NpcHurtPacket hurt)
        {
            if (hurt.AttackerId != PlayerId) _cast?.RemotePunch(hurt.AttackerId);
            if (_cast?.HurtShared(hurt.NpcId) is { } npc) NpcHit?.Invoke(hurt.AttackerId, npc);
            return;
        }
        if (packet is WorldClockPacket clock)
        {
            ClockReceived?.Invoke(clock);
            return;
        }
        if (packet is BelongingsPacket belongings)
        {
            BelongingsReceived?.Invoke(belongings);
            return;
        }
        if (packet is ChatLinePacket line)
        {
            ChatReceived?.Invoke(line);
            return;
        }
        if (packet is PlayerListPacket list)
        {
            PlayersChanged?.Invoke(list);
            return;
        }
        if (packet is ChestContentsPacket chest)
        {
            ChestAnswered?.Invoke(chest);
            return;
        }
        if (packet is TreeChangesPacket trees)
        {
            foreach (var change in trees.Events) TreeChanged?.Invoke(change);
            return;
        }
        if (packet is PlayerHitPacket hit)
        {
            if (hit.TargetId == PlayerId && _player.IsWalking) _player.Health.TakeDamage(hit.Damage, Core.Player.DamageCause.Hit);
            if (hit.AttackerId != PlayerId) _cast?.RemotePunch(hit.AttackerId);
            if (hit.TargetId != PlayerId) _cast?.RemoteHurt(hit.TargetId);
            PlayerHit?.Invoke(hit.AttackerId, hit.TargetId, hit.Damage);
            return;
        }
        if (packet is not BlockChangesPacket changes) return;
        foreach (var change in changes.Changes)
            if (_ownEdits.Accepts(change, changes.Handled)) _waiting.Add(change);
        _applyWaiting = true;
    }

    // Applies server changes whose chunk is loaded; straight to the world, so they are not sent back.
    private void ApplyWaiting()
    {
        _waiting.Take(_world.Provider.IsChunkLoaded, (x, y, z, block) =>
        {
            if (_world.GetBlockAt(x, y, z) != block) _world.SetBlock(x, y, z, block);
            BlocksApplied++;
        });
    }

    /// <summary>One line for the overlay: server, players and corrections, or why the connection ended.</summary>
    public string Status
    {
        get
        {
            var client = _join.Client;
            if (client.State is ClientState.Failed or ClientState.Disconnected) return $"{_join.Server}: {client.FailureReason ?? "disconnected"}";
            if (_replication.Players is not { } players) return $"{_join.Server}: {client.State}";
            return $"{_join.Server}: {players.RemotePlayers().Count + 1} players, correction {players.LastCorrection:F2}, blocks {BlocksApplied}"
                + (_waiting.Count > 0 ? $" (+{_waiting.Count} waiting)" : "");
        }
    }

    public void Update(float seconds)
    {
        if (_ended) return;
        _replication.Held = _player.SelectedBlockId;
        _replication.Update(seconds, Sample);
        if (_outgoing.Count > 0 && _replication.Network.Welcome is { } welcome)
        {
            // What does not go out now stays for the next frame: the server counts the changes, so none may be left out.
            foreach (var chunk in _outgoing.Chunk(Protocol.MaxBlockChangesPerPacket).ToList())
            {
                if (_replication.Network.Send(new BlockEditsPacket(welcome.ConnectionGeneration, chunk)) != SendResult.Sent) break;
                _outgoing.RemoveRange(0, chunk.Length);
            }
        }
        // Once for all packets of this frame (joining brings hundreds), and as chunks load over time, about four times a second.
        _sinceWaitingCheck += seconds;
        if (_applyWaiting || _sinceWaitingCheck >= 0.25f) { _sinceWaitingCheck = 0; _applyWaiting = false; ApplyWaiting(); }
        if (_join.Client.State is ClientState.Failed or ClientState.Disconnected)
        {
            _ended = true;
            _cast?.UpdateRemotePlayers(seconds, []);
            Console.WriteLine($"[Multiplayer] {Status}");
            Lost?.Invoke(new LostConnection(_join.Server, _join.Client.Goodbye));
            return;
        }
        if (_replication.Players is not { HasState: true } players) return;
        float alpha = (float)Math.Clamp(_replication.TickAlpha, 0, 1);
        var feet = Vector3.Lerp(WorldWrap.NearestImage(players.PreviousPredicted.Feet, players.Predicted.Feet), players.Predicted.Feet, alpha);
        _player.Follow(players.Predicted, feet, seconds, moved: players.Epoch != _epoch);
        _epoch = players.Epoch;
        var others = players.RemotePlayers();
        _others = [.. others.Select(p => (p.PlayerId, Near(p.Position)))];
        _cast?.UpdateRemotePlayers(seconds, others.Select(p => (p.PlayerId, Near(p.Position), p.YawDegrees, p.Walking, p.Held)).ToList());
    }

    private float _sinceWaitingCheck;
    private bool _applyWaiting;
    private byte _epoch;

    private PlayerReplicationClient.TickInput Sample()
    {
        if (!_synced && _replication.Players is { HasState: true } players)
        {
            // Before the first command: start in the mode the server has the player in, looking where they looked when they left.
            _synced = true;
            _player.Look(players.Predicted.YawDegrees, players.Predicted.PitchDegrees);
            if (players.Predicted.Walking != _player.IsWalking) _player.ToggleWalkMode();
        }
        var command = _movement.LastCommand;
        return new PlayerReplicationClient.TickInput(command with { YawDegrees = _player.Camera.Yaw, MovementFraction = 1 }, _player.Camera.Pitch, _player.IsWalking);
    }

    public void Exit()
    {
        _rules.Changed -= OnLocalChange;
        _rules.FluidsFlow = true;
        _player.RespawnOnServer = null;
        if (_cast != null) _cast.ServerNpcs = null;
        _join.Client.PacketReceived -= OnPacket;
        _movement.NetworkDriven = false;
        var client = _join.Client;
        // Disconnecting drops what is still queued, such as the last change of the inventory.
        for (int i = 0; i < 5 && client.State == ClientState.Playing; i++)
        {
            client.Update();
            Thread.Sleep(10);
        }
        client.Disconnect();
        // Give the goodbye a moment to leave before the socket closes.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (client.State == ClientState.Disconnecting && watch.ElapsedMilliseconds < 300)
        {
            client.Update();
            Thread.Sleep(5);
        }
        client.Dispose();
        PendingJoin.RestoreWorld(_settings, _join.Restore);
    }
}
