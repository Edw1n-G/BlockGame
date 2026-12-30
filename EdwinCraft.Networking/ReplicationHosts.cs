using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// Server runtime for player replication: owns the <see cref="NetworkServer"/>, a 60 Hz <see cref="FixedTick"/> and
/// <see cref="ServerPlayers"/>. <see cref="Update"/> takes real elapsed time (any frame or loop rate), polls the
/// network and runs whole simulation ticks; every <see cref="SnapshotEveryTicks"/> ticks each joined player gets a
/// snapshot. No threads and no window: a dedicated server loop or a hosting game calls it.
/// </summary>
public sealed class PlayerReplicationServer : IDisposable
{
    /// <summary>Snapshots go out every this many ticks (20 per second at 60 Hz).</summary>
    public const int SnapshotEveryTicks = 3;

    private readonly FixedTick _tick = new(PlayerSimulation.TickRate);

    public PlayerReplicationServer(NetworkServer network, PlayerSimulation simulation, Func<int, PlayerSimState> spawn)
    {
        Network = network;
        Players = new ServerPlayers(simulation, spawn);
        Combat = new ServerCombat(Players);
        Trees = new ServerTrees(Players.StateOf);
        network.PlayerJoined += player =>
        {
            Players.Add(player, StartOf?.Invoke(player));
            if (Blocks != null)
                foreach (var backlog in Blocks.Backlog(player)) network.Send(player, backlog);
            foreach (var backlog in Trees.Backlog(player)) network.Send(player, backlog);
            foreach (var history in TreeHistory?.Backlog(player) ?? []) network.Send(player, history);
            if (Clock != null) network.Send(player, Clock.PacketFor(player));
            if (Npcs != null) network.Send(player, Npcs.KindsFor(player));
            if (Belongings != null)
            {
                var kept = Belongings(player);
                if (kept != null) _belongings[player.PlayerId] = kept;
                network.Send(player, new BelongingsPacket(player.ConnectionGeneration, kept));
            }
            SendPlayerList();
        };
        network.PlayerLeft += (player, _) =>
        {
            if (Players.StateOf(player.PlayerId) is { } last) PlayerLeaving?.Invoke(player, last);
            Players.Remove(player.PlayerId);
            Blocks?.Remove(player.PlayerId);
            Combat.Remove(player.PlayerId);
            Chat.Remove(player.PlayerId);
            Trees.Remove(player.PlayerId);
            TreeHistory?.Remove(player.PlayerId);
            Chests?.Remove(player.PlayerId);
            Npcs?.Forget(player);
            Clock?.Remove(player.PlayerId);
            _respawnedAt.Remove(player.PlayerId);
            _belongings.Remove(player.PlayerId);
            SendPlayerList();
        };
        network.PacketReceived += (player, packet) =>
        {
            if (packet is InputBatchPacket batch) Players.Admit(player, batch);
            else if (packet is BlockEditsPacket edits) Blocks?.Admit(player, edits);
            else if (packet is HitPacket hit) Combat.Admit(player, hit);
            else if (packet is NpcHitPacket npcHit) Npcs?.Admit(player, npcHit);
            else if (packet is NpcFeedPacket feed) Npcs?.Admit(player, feed);
            else if (packet is TreeEditsPacket trees) Trees.Admit(player, trees);
            else if (packet is TreeHistoryEditsPacket history) TreeHistory?.Admit(player, history);
            else if (packet is ChestMovePacket chest) Chests?.Admit(player, chest);
            else if (packet is SleepPacket sleep) Clock?.Sleep(player, sleep);
            else if (packet is RespawnPacket respawn) Respawn(player, respawn);
            else if (packet is ChatSayPacket say) Chat.Admit(player, say);
            else if (packet is BelongingsPacket { Belongings: { } now } && Belongings != null) _belongings[player.PlayerId] = now;
        };
    }

    private void SendPlayerList()
    {
        var players = Network.Players.Select(p => (p.PlayerId, p.Name)).ToList();
        foreach (var player in Network.Players) Network.Send(player, new PlayerListPacket(player.ConnectionGeneration, players));
    }

    /// <summary>What players say to each other.</summary>
    public ServerChat Chat { get; } = new();

    /// <summary>Where a joining player starts; null, or null for a player, is the spawn.</summary>
    public Func<ConnectedPlayer, PlayerSimState?>? StartOf { get; set; }

    /// <summary>
    /// What this server kept for a joining player (inventory, health, bed), null for nothing. Without this function players
    /// keep it in their own games. The server believes what their games report from then on; it does not check how a player got something.
    /// </summary>
    public Func<ConnectedPlayer, Belongings?>? Belongings { get; set; }
    private readonly Dictionary<int, Belongings> _belongings = new();

    /// <summary>What a joined player has, as their game last said; null before it did.</summary>
    public Belongings? BelongingsOf(int playerId) => _belongings.GetValueOrDefault(playerId);

    /// <summary>A joined player's connection ended; with where they were.</summary>
    public event Action<ConnectedPlayer, PlayerSimState>? PlayerLeaving;

    /// <summary>Punches between players.</summary>
    public ServerCombat Combat { get; }

    /// <summary>Tree cuts and planted saplings, relayed to everyone.</summary>
    public ServerTrees Trees { get; }

    /// <summary>What was done to trees that grow by rules; null until <see cref="EnableTreeHistory"/>, which no server does yet.</summary>
    public ServerTreeHistory? TreeHistory { get; private set; }

    /// <summary>Keeps <paramref name="history"/> for all players, in the time of <paramref name="clock"/>. Call it with the clock of <see cref="EnableClock"/>.</summary>
    public void EnableTreeHistory(Core.Vegetation.Growth.TreeHistory history, WorldClock clock) =>
        TreeHistory = new ServerTreeHistory(history, clock, Players.StateOf);

    /// <summary>Block edit authority; null until <see cref="EnableBlocks"/> (then edits from clients are ignored).</summary>
    public ServerBlocks? Blocks { get; private set; }

    /// <summary>Accepts block edits from players, changing the server's world through <paramref name="setBlock"/>.</summary>
    public void EnableBlocks(Func<int, int, int, ushort> getBlock, Action<int, int, int, ushort> setBlock, int blockCount, Func<ushort, bool>? canStand = null) =>
        Blocks = new ServerBlocks(getBlock, setBlock, blockCount, Players.StateOf, canStand);

    /// <summary>What is in the chests; null until <see cref="EnableChests"/>.</summary>
    public ServerChests? Chests { get; private set; }

    /// <summary>Lets players use the chests of this server's world. Call it after <see cref="EnableBlocks"/>.</summary>
    /// <param name="chest">The chest block.</param>
    /// <param name="furnace">The furnace block, cold and burning; 0 for none.</param>
    /// <param name="smelting">What furnaces do; null for none.</param>
    public void EnableChests(Core.Player.Chests chests, Func<int, int, int, ushort> getBlock, ushort chest, int blockCount,
        (ushort Cold, ushort Lit) furnace = default, Core.Player.Smelting? smelting = null)
    {
        var furnaces = furnace.Cold == 0 || smelting == null ? null : new Core.Player.Furnaces(chests, smelting, furnace.Cold, furnace.Lit,
            (x, y, z) => getBlock(x, y, z), (x, y, z, block) => Blocks!.Change(new BlockChange(x, y, z, block)));
        var server = Chests = new ServerChests(chests, getBlock, chest, blockCount, Players.StateOf, furnaces);
        if (furnaces != null) furnaces.Changed += server.Refresh;
        Blocks!.Changing += (player, change) =>
        {
            ushort old = getBlock(change.X, change.Y, change.Z);
            // A cold furnace and a burning one are the same furnace.
            bool same = change.Block == old || furnaces != null && furnaces.IsFurnace(old) && furnaces.IsFurnace(change.Block);
            if (!same && server.Holds(old)) server.Break(player, change.X, change.Y, change.Z);
        };
    }

    /// <summary>Plants and food that change over time; null until <see cref="EnableSlowChanges"/>.</summary>
    public Core.Rules.SlowChanges? SlowChanges { get; private set; }

    /// <summary>Lets plants grow and food cook in this server's world. Call it after <see cref="EnableBlocks"/>.</summary>
    public void EnableSlowChanges(Core.Blocks.BlockRegistry registry, Func<int, int, int, ushort> getBlock)
    {
        var blocks = Blocks!;
        var changes = SlowChanges = new Core.Rules.SlowChanges(registry, (x, y, z) => getBlock(x, y, z), (x, y, z, block) => blocks.Change(new BlockChange(x, y, z, block)));
        blocks.Changed += e => changes.Notice(e.X, e.Y, e.Z, e.Block);
    }

    /// <summary>Water and lava that run into gaps; null until <see cref="EnableFluids"/>.</summary>
    public Core.Rules.FluidFlow? Fluids { get; private set; }

    /// <summary>Cells that fluids change per second, for all players together.</summary>
    public const double FluidChangesPerSecond = 120;
    /// <summary>Fluids stop this far from every player, in blocks along each axis, like at the edge of the loaded world in a local game.</summary>
    public const float FluidReach = 128;

    /// <summary>Lets fluids run into the gaps that players make in this server's world. Call it after <see cref="EnableBlocks"/>.</summary>
    public void EnableFluids(Core.Blocks.BlockRegistry registry, Func<int, int, int, ushort> getBlock)
    {
        var blocks = Blocks!;
        var fluids = Fluids = new Core.Rules.FluidFlow(registry, (x, y, z) => IsNearAPlayer(x, y, z) ? getBlock(x, y, z) : null,
            (x, y, z, block) => blocks.Change(new BlockChange(x, y, z, block)), registry.GetRoleBlock(Core.Blocks.BlockRoles.Stone), FluidChangesPerSecond);
        blocks.Edited += e =>
        {
            FindFeet();
            if (e.Block == 0) fluids.Open(e.X, e.Y, e.Z);
            else if (registry.IsFluid(e.Block)) fluids.Placed(e.X, e.Y, e.Z);
        };
    }

    // Where the players are, looked up once per tick: a step of the fluids asks for hundreds of cells.
    private readonly List<System.Numerics.Vector3> _feet = new();

    private void FindFeet()
    {
        _feet.Clear();
        foreach (var player in Network.Players)
            if (Players.StateOf(player.PlayerId) is { } state) _feet.Add(state.Feet);
    }

    private bool IsNearAPlayer(int x, int y, int z)
    {
        foreach (var feet in _feet)
        {
            var there = WorldWrap.NearestImage(new System.Numerics.Vector3(x, y, z), feet);
            if (Math.Abs(there.X - feet.X) <= FluidReach && Math.Abs(y - feet.Y) <= FluidReach && Math.Abs(there.Z - feet.Z) <= FluidReach) return true;
        }
        return false;
    }

    /// <summary>The time of day and weather everyone follows; null until <see cref="EnableClock"/> (then every player keeps an own time).</summary>
    public ServerClock? Clock { get; private set; }

    /// <summary>Makes this server's <paramref name="clock"/> the one of every player.</summary>
    public void EnableClock(WorldClock clock, float dayLengthSeconds) => Clock = new ServerClock(clock, dayLengthSeconds);

    /// <summary>The NPCs everyone meets; null until <see cref="EnableNpcs"/> (then every player has their own).</summary>
    public ServerNpcs? Npcs { get; private set; }

    /// <summary>Runs <paramref name="population"/> on this server for all players.</summary>
    /// <param name="isFood">Whether a block in the hand of a player lures animals.</param>
    /// <param name="nameOf">The name of a block, for what animals give into a jug.</param>
    public void EnableNpcs(Core.Characters.NpcPopulation population, Func<ushort, bool>? isFood = null, Func<ushort, string?>? nameOf = null) =>
        Npcs = new ServerNpcs(population, Players, Combat, isFood, nameOf);

    public NetworkServer Network { get; }
    public ServerPlayers Players { get; }

    /// <summary>Ticks between two respawns of a player. Looking up a bed can generate terrain, so nobody may ask for it all the time.</summary>
    public const uint RespawnTicks = PlayerSimulation.TickRate;
    private readonly Dictionary<int, uint> _respawnedAt = new();

    /// <summary>Whether a block is a bed a player can come back to; null means nobody has one.</summary>
    public Func<int, int, int, bool>? IsBed { get; set; }

    private void Respawn(ConnectedPlayer player, RespawnPacket packet)
    {
        if (_respawnedAt.TryGetValue(player.PlayerId, out uint last) && Players.Tick - last < RespawnTicks) return;
        _respawnedAt[player.PlayerId] = Players.Tick;
        bool bed = packet.Bed is { } b && IsBed?.Invoke(b.X, b.Y, b.Z) == true;
        Players.Respawn(player.PlayerId, bed ? new System.Numerics.Vector3(packet.Bed!.Value.X + 0.5f, packet.Bed.Value.Y + 1, packet.Bed.Value.Z + 0.5f) : null);
    }

    /// <summary>Polls the network and runs the fixed ticks due for <paramref name="seconds"/> of real time.</summary>
    public void Update(double seconds)
    {
        Network.Update();
        int steps = _tick.Advance(seconds);
        for (int i = 0; i < steps; i++)
        {
            Players.Step();
            Blocks?.Advance(_tick.StepSeconds);
            SlowChanges?.Tick(_tick.StepSeconds);
            if (Fluids is { Busy: true } fluids)
            {
                FindFeet();
                fluids.Tick(_tick.StepSeconds);
            }
            Chests?.Advance(_tick.StepSeconds);
            Combat.Advance(_tick.StepSeconds);
            Chat.Advance(_tick.StepSeconds);
            Trees.Advance(_tick.StepSeconds);
            if (Clock?.Advance(_tick.StepSeconds, Network.Players) == true)
                foreach (var player in Network.Players) Network.Send(player, Clock.PacketFor(player));
            Npcs?.Advance(_tick.StepSeconds, Network.Players);
            if (Npcs != null && Players.Tick % ServerNpcs.SnapshotEveryTicks == 0)
                foreach (var player in Network.Players)
                {
                    var snapshot = Npcs.SnapshotFor(player);
                    if (Npcs.HomesFor(player, snapshot) is { } homes) Network.Send(player, homes);
                    Network.Send(player, snapshot);
                }
            if (Players.Tick % SnapshotEveryTicks == 0)
                foreach (var player in Network.Players) Network.Send(player, Players.SnapshotFor(player));
        }
        var treeEvents = Trees.Drain();
        if (treeEvents.Count > 0)
            foreach (var player in Network.Players)
            foreach (var packet in ServerTrees.Packets(player.ConnectionGeneration, treeEvents))
                Network.Send(player, packet);
        if (TreeHistory?.Drain() is { Count: > 0 } treeChanges)
            foreach (var player in Network.Players)
            foreach (var packet in ServerTreeHistory.Packets(player.ConnectionGeneration, treeChanges))
                Network.Send(player, packet);
        foreach (var (name, text) in Chat.Drain())
            foreach (var player in Network.Players)
                Network.Send(player, new ChatLinePacket(player.ConnectionGeneration, name, text));
        var hits = Combat.Drain();
        if (hits.Count > 0)
            foreach (var player in Network.Players)
            foreach (var (attacker, target) in hits)
                Network.Send(player, new PlayerHitPacket(player.ConnectionGeneration, attacker, target, ServerCombat.Damage));
        var npcHits = Npcs?.Drain() ?? [];
        if (npcHits.Count > 0)
            foreach (var player in Network.Players)
            foreach (var (attacker, npc) in npcHits)
                Network.Send(player, new NpcHurtPacket(player.ConnectionGeneration, attacker, npc));
        foreach (var (id, answer) in Chests?.Drain() ?? [])
            if (Network.Players.FirstOrDefault(p => p.PlayerId == id) is { } receiver)
                Network.Send(receiver, answer with { ConnectionGeneration = receiver.ConnectionGeneration });
        if (Blocks == null) return;
        var (accepted, corrections) = Blocks.Drain();
        foreach (var player in Network.Players)
        {
            foreach (var packet in ServerBlocks.Packets(player.ConnectionGeneration, Blocks.HandledOf(player.PlayerId), accepted)) Network.Send(player, packet);
            if (corrections.TryGetValue(player.PlayerId, out var mine))
                foreach (var packet in ServerBlocks.Packets(player.ConnectionGeneration, Blocks.HandledOf(player.PlayerId), mine)) Network.Send(player, packet);
        }
    }

    public void Dispose() => Network.Dispose();
}

/// <summary>
/// Client runtime for player replication: owns the <see cref="NetworkClient"/> and, once welcomed, a
/// <see cref="ClientPlayers"/> built with the server's fly speed. <see cref="Update"/> takes real elapsed time and a
/// function that samples the current input; it runs one predicted command per 60 Hz tick and sends each batch.
/// The camera can draw <see cref="ClientPlayers.Predicted"/> every frame, independent of the tick.
/// </summary>
public sealed class PlayerReplicationClient : IDisposable
{
    // Up to 12 ticks per update, so a client drawing only 5-10 frames per second still sends every command.
    private readonly FixedTick _tick = new(PlayerSimulation.TickRate, maxStepsPerFrame: 12);
    private readonly Func<int, int, int, bool> _isSolid;
    private readonly Func<int, int, int, bool>? _isFluid;
    private readonly Func<int, int, int, EdwinCraft.Core.Blocks.BlockShape>? _shapeAt;
    private readonly Func<System.Numerics.Vector3, System.Numerics.Vector2>? _current;
    private readonly uint _firstSequence;

    public PlayerReplicationClient(NetworkClient network, Func<int, int, int, bool> isSolid, Func<int, int, int, bool>? isFluid = null, uint firstSequence = 1,
        Func<int, int, int, EdwinCraft.Core.Blocks.BlockShape>? shapeAt = null, Func<System.Numerics.Vector3, System.Numerics.Vector2>? current = null)
    {
        Network = network;
        _isSolid = isSolid;
        _isFluid = isFluid;
        _firstSequence = firstSequence;
        _shapeAt = shapeAt;
        _current = current;
        network.PacketReceived += packet =>
        {
            // It can come before the first snapshot.
            if (packet is PlayerListPacket list)
            {
                _list = list;
                Players?.OnPlayers(list);
            }
            if (packet is not PlayerSnapshotPacket snapshot || Network.Welcome is not { } welcome) return;
            if (Players == null || Players.ConnectionGeneration != welcome.ConnectionGeneration)
            {
                Players = Create(welcome);
                if (_list != null) Players.OnPlayers(_list);
            }
            Players.OnSnapshot(snapshot);
        };
    }

    public NetworkClient Network { get; }
    /// <summary>Fraction (0..1) of the next tick already elapsed; blend <see cref="ClientPlayers.PreviousPredicted"/> to <see cref="ClientPlayers.Predicted"/> by it.</summary>
    public double TickAlpha => _tick.Alpha;

    private PlayerListPacket? _list;

    /// <summary>Null until the first snapshot arrived.</summary>
    public ClientPlayers? Players { get; private set; }

    /// <summary>The block in this player's hand, for the others to see; 0 for none.</summary>
    public ushort Held { get; set; }

    // Commands of the last updates that sent some: as many packets may be lost in a row without losing input.
    private readonly int[] _stepsBefore = new int[3];
    private uint _update;

    /// <summary>One tick of input: the command, the view pitch and whether the player wants to walk.</summary>
    public readonly record struct TickInput(PlayerCommand Command, float PitchDegrees, bool Walk);

    public void Update(double seconds, Func<TickInput> sampleInput)
    {
        Network.Update();
        if (Players == null || Network.State != ClientState.Playing) return;
        Players.AdvanceClock(seconds);
        int steps = _tick.Advance(seconds);
        if (steps == 0) return;
        for (int i = 0; i < steps; i++)
        {
            var input = sampleInput();
            Players.Predict(input.Command, input.PitchDegrees, input.Walk);
        }
        Players.Held = Held;
        // One packet per update: this update's commands plus repeats of older ones. With few frames per second each packet
        // brings several new commands, and a fixed number of repeats would not even cover one lost packet.
        int repeats = Math.Max(ClientPlayers.RedundantCommands - 1, _stepsBefore.Sum());
        _stepsBefore[_update++ % _stepsBefore.Length] = steps;
        if (Players.Batch(steps + repeats) is { } batch) Network.Send(batch);
    }

    private ClientPlayers Create(WelcomePacket welcome) =>
        new(new PlayerSimulation(_isSolid, _isFluid, welcome.World.PlayerMoveSpeed, _shapeAt, _current), welcome.PlayerId, welcome.ConnectionGeneration, _firstSequence);

    public void Dispose() => Network.Dispose();
}
