using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's half of player replication. Admits input batches from their owners (identity comes from the
/// connection, never from the packet), runs each player one command per fixed tick through Core's
/// <see cref="PlayerSimulation"/>, and builds snapshots that acknowledge the newest processed command.
/// <para>
/// Rules: commands at or before the last processed one are ignored (duplicates, replays); commands too far ahead are
/// dropped; at most <see cref="MaxBufferedCommands"/> wait, the oldest go first, so a backlog adds no speed. When the
/// next command is missing the player waits <see cref="GraceTicks"/> ticks, then that command counts as lost and the
/// player moves with neutral input (keeping view and mode), so a dead client cannot keep running.
/// </para>
/// Owner-thread only: call from the server's fixed tick.
/// </summary>
public sealed class ServerPlayers
{
    /// <summary>
    /// Commands that may wait for their tick per player (about 270 ms at 60 Hz): enough for a client that draws only a
    /// few frames per second and sends its commands in bursts, small enough that a backlog cannot build up.
    /// </summary>
    public const int MaxBufferedCommands = 16;
    /// <summary>Commands further ahead of the last processed one than this are dropped.</summary>
    public const int MaxCommandsAhead = 256;
    /// <summary>Ticks a missing command is waited for before it counts as lost.</summary>
    public const int GraceTicks = 4;

    private sealed class Entry(ConnectedPlayer player, PlayerSimState state)
    {
        public ConnectedPlayer Player { get; } = player;
        public PlayerSimState State { get; set; } = state;
        public uint? LastProcessed { get; set; }
        public Dictionary<uint, WireCommand> Waiting { get; } = new();
        public int MissingTicks { get; set; }
        public byte Epoch { get; set; }
        public ushort Held { get; set; }
    }

    private readonly PlayerSimulation _simulation;
    private readonly Func<int, PlayerSimState> _spawn;
    private readonly Dictionary<int, Entry> _players = new();

    /// <param name="spawn">Start state for a joining player (by player id).</param>
    public ServerPlayers(PlayerSimulation simulation, Func<int, PlayerSimState> spawn)
    {
        _simulation = simulation;
        _spawn = spawn;
    }

    /// <summary>Server ticks run so far; snapshots carry it.</summary>
    public uint Tick { get; private set; }
    public int Count => _players.Count;
    /// <summary>Commands that counted as lost (never arrived in time), over all players.</summary>
    public long LostCommands { get; private set; }

    /// <param name="start">Where the player starts; null is the spawn.</param>
    public void Add(ConnectedPlayer player, PlayerSimState? start = null) => _players[player.PlayerId] = new Entry(player, start ?? _spawn(player.PlayerId));

    public void Remove(int playerId) => _players.Remove(playerId);

    public PlayerSimState? StateOf(int playerId) => _players.TryGetValue(playerId, out var e) ? e.State : null;

    /// <summary>The block in a player's hand, as their game says; 0 for none.</summary>
    public ushort HeldBy(int playerId) => _players.TryGetValue(playerId, out var e) ? e.Held : (ushort)0;

    /// <summary>Newest processed command of a player, or null before the first.</summary>
    public uint? LastProcessed(int playerId) => _players.TryGetValue(playerId, out var e) ? e.LastProcessed : null;

    /// <summary>Moves a player discontinuously (teleport, respawn); clients reset prediction and interpolation.</summary>
    public void Teleport(int playerId, System.Numerics.Vector3 feet)
    {
        if (!_players.TryGetValue(playerId, out var e)) return;
        e.State = e.State with { Feet = feet, VerticalVelocity = 0, OnGround = false };
        e.Epoch++;
    }

    /// <summary>Puts a player who died at <paramref name="feet"/>, or at their spawn when null.</summary>
    public void Respawn(int playerId, System.Numerics.Vector3? feet) => Teleport(playerId, feet ?? _spawn(playerId).Feet);

    /// <summary>
    /// Shoves a player (a punch): walking bodies move by <paramref name="offset"/> through collision and are thrown up
    /// with <paramref name="lift"/>; flying players just move. Not a teleport: the client corrects its prediction.
    /// </summary>
    public void Push(int playerId, System.Numerics.Vector3 offset, float lift)
    {
        if (!_players.TryGetValue(playerId, out var e)) return;
        e.State = _simulation.Shove(e.State, offset, lift);
    }

    /// <summary>Takes the commands of an input batch that <paramref name="sender"/> sent (the server checked its generation).</summary>
    public void Admit(ConnectedPlayer sender, InputBatchPacket batch)
    {
        if (!_players.TryGetValue(sender.PlayerId, out var e) || e.Player.ConnectionGeneration != batch.ConnectionGeneration) return;
        e.Held = batch.Held;
        foreach (var command in batch.Commands)
        {
            // The first command ever received fixes where this player's numbering starts.
            e.LastProcessed ??= command.Sequence - 1;
            int ahead = Sequence.Distance(command.Sequence, e.LastProcessed.Value);
            if (ahead <= 0 || ahead > MaxCommandsAhead || e.Waiting.ContainsKey(command.Sequence)) continue;
            e.Waiting[command.Sequence] = command;
        }
        // Too many waiting: the oldest count as lost, so the player never runs behind by more than the buffer.
        while (e.Waiting.Count > MaxBufferedCommands)
        {
            uint oldest = e.Waiting.Keys.MinBy(s => Sequence.Distance(s, e.LastProcessed!.Value));
            e.Waiting.Remove(oldest);
            LostCommands += Sequence.Distance(oldest, e.LastProcessed!.Value);
            e.LastProcessed = oldest;
            e.MissingTicks = 0;
        }
    }

    /// <summary>Runs one fixed tick for every player.</summary>
    public void Step()
    {
        Tick++;
        foreach (var e in _players.Values)
        {
            if (e.LastProcessed is not { } last) continue; // No input yet: the player stands at the spawn.
            uint next = last + 1;
            if (e.Waiting.Remove(next, out var command))
            {
                Run(e, command);
                e.LastProcessed = next;
                e.MissingTicks = 0;
            }
            else if (++e.MissingTicks > GraceTicks)
            {
                // Lost: neutral input with the last view and mode.
                Run(e, new WireCommand(next, default, e.State.YawDegrees, e.State.PitchDegrees, false, e.State.Walking));
                e.LastProcessed = next;
                LostCommands++;
                e.MissingTicks = 0;
            }
        }
    }

    private void Run(Entry e, in WireCommand command) =>
        e.State = _simulation.Step(e.State, ToCommand(command), command.PitchDegrees, command.Walk);

    /// <summary>The Core command for a wire command (one full tick of input).</summary>
    public static PlayerCommand ToCommand(in WireCommand command) => new(command.Axes, command.YawDegrees, command.Sprint);

    /// <summary>The wire form of a player's state.</summary>
    public static PlayerState ToWire(int playerId, in PlayerSimState s, byte epoch, ushort held = 0) =>
        new(playerId, s.Feet, s.YawDegrees, s.PitchDegrees, s.Walking, s.VerticalVelocity, s.OnGround, epoch, held);

    /// <summary>Players farther away than this, in blocks along the ground, are in fewer snapshots: a figure is a few pixels high there.</summary>
    public const float NearDistance = 256;
    /// <summary>Of those far away, one snapshot has every so many (so each comes twice a second).</summary>
    public const int FarEvery = 10;

    private readonly List<Entry> _others = [];

    /// <summary>
    /// A snapshot for <paramref name="viewer"/>, acknowledging the viewer's commands: the viewer, the players near and in turn
    /// some of those far away. When they are more than fit, they take turns, too.
    /// </summary>
    public PlayerSnapshotPacket SnapshotFor(ConnectedPlayer viewer)
    {
        uint round = Tick / PlayerReplicationServer.SnapshotEveryTicks;
        _players.TryGetValue(viewer.PlayerId, out var self);
        _others.Clear();
        foreach (var e in _players.Values)
            if (e != self && (self == null || (round + (uint)e.Player.PlayerId) % FarEvery == 0 || IsNear(self.State.Feet, e.State.Feet))) _others.Add(e);
        var players = new List<PlayerState>(Math.Min(_others.Count + 1, Protocol.MaxPlayersPerSnapshot));
        if (self != null) players.Add(ToWire(viewer.PlayerId, self.State, self.Epoch, self.Held));
        int room = Math.Min(_others.Count, Protocol.MaxPlayersPerSnapshot - players.Count);
        int first = room == _others.Count ? 0 : (int)(round * (uint)room % (uint)_others.Count);
        for (int i = 0; i < room; i++)
        {
            var e = _others[(first + i) % _others.Count];
            players.Add(ToWire(e.Player.PlayerId, e.State, e.Epoch, e.Held));
        }
        return new PlayerSnapshotPacket(viewer.ConnectionGeneration, Tick, self?.LastProcessed, players);
    }

    private static bool IsNear(System.Numerics.Vector3 viewer, System.Numerics.Vector3 feet)
    {
        var there = Core.Common.WorldWrap.NearestImage(feet, viewer);
        float x = there.X - viewer.X, z = there.Z - viewer.Z;
        return x * x + z * z <= NearDistance * NearDistance;
    }
}
