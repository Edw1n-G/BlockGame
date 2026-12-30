using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// The client's half of player replication.
/// <para>
/// Own player: every fixed tick <see cref="Predict"/> numbers a command, runs it at once through the same
/// <see cref="PlayerSimulation"/> as the server (so movement feels immediate) and keeps it until a snapshot
/// acknowledges it. A snapshot resets the prediction to the server's state and replays the commands it has not
/// processed yet; <see cref="LastCorrection"/> says how far that moved the prediction. Each input batch repeats the
/// newest unacknowledged commands, so a lost packet loses no input.
/// </para>
/// <para>
/// Other players: snapshots are kept per player and <see cref="RemotePlayers"/> interpolates between them at a render
/// time <see cref="InterpolationDelay"/> ticks behind the server, holding the last state instead of guessing
/// further. A new <see cref="PlayerState.Epoch"/> (teleport) drops a player's history so it does not slide.
/// </para>
/// Owner-thread only.
/// </summary>
public sealed class ClientPlayers
{
    /// <summary>Unacknowledged commands kept for replay; when the server falls further behind, prediction restarts from its state.</summary>
    public const int HistoryLimit = 128;
    /// <summary>Commands repeated in every input batch.</summary>
    public const int RedundantCommands = 8;
    /// <summary>Remote players are shown at least this many ticks behind the server (two snapshot intervals at 20 Hz).</summary>
    public const double InterpolationDelayTicks = 6;
    /// <summary>Snapshots kept per remote player.</summary>
    public const int RemoteHistory = 32;

    private readonly PlayerSimulation _simulation;
    private readonly List<WireCommand> _history = new();
    private readonly Dictionary<int, List<(uint Tick, PlayerState State)>> _remote = new();
    private uint _nextSequence;
    private uint? _newestTick;
    private byte _epoch;
    // Estimated server time minus the newest snapshot's tick, in ticks: relative, so tick wraparound does not matter.
    private double _lead;
    // What the newest snapshot says the clock is wrong by; taken off little by little, or everyone would twitch with every
    // early or late packet.
    private double _error;
    /// <summary>Correction of the clock per tick.</summary>
    private const double ClockRate = 0.1;
    private readonly PlaybackDelay _delay = new(InterpolationDelayTicks);

    public ClientPlayers(PlayerSimulation simulation, int localPlayerId, uint connectionGeneration, uint firstSequence = 1)
    {
        _simulation = simulation;
        LocalPlayerId = localPlayerId;
        ConnectionGeneration = connectionGeneration;
        _nextSequence = firstSequence;
    }

    public int LocalPlayerId { get; }
    public uint ConnectionGeneration { get; }
    /// <summary>Whether the first snapshot arrived; until then the client does not know where it is and sends nothing.</summary>
    public bool HasState { get; private set; }
    /// <summary>Changes when the server moved the own player to another place (respawn, teleport).</summary>
    public byte Epoch => _epoch;
    /// <summary>The predicted own state after the newest tick.</summary>
    public PlayerSimState Predicted { get; private set; }
    /// <summary>The predicted state one tick earlier; drawing blends from it to <see cref="Predicted"/> between ticks.</summary>
    public PlayerSimState PreviousPredicted { get; private set; }
    /// <summary>How far the last snapshot moved the prediction, in blocks (0 when prediction was right).</summary>
    public float LastCorrection { get; private set; }
    /// <summary>The block in the own hand, sent along for the others to see; 0 for none.</summary>
    public ushort Held { get; set; }
    /// <summary>Commands waiting for acknowledgment.</summary>
    public int PendingCommands => _history.Count;
    /// <summary>Newest snapshot tick received, or null.</summary>
    public uint? NewestTick => _newestTick;
    /// <summary>
    /// Estimated server time in ticks after <see cref="NewestTick"/>: grows with <see cref="AdvanceClock"/> and is
    /// pulled back toward each new snapshot.
    /// </summary>
    public double TicksSinceNewest => _lead;
    /// <summary>How many ticks behind the server remote players are shown now; see <see cref="PlaybackDelay"/>.</summary>
    public double InterpolationDelay => _delay.Ticks;

    /// <summary>
    /// Numbers and predicts one tick of input and returns the batch to send (null before the first snapshot).
    /// </summary>
    public InputBatchPacket? Predict(in PlayerCommand command, float pitchDegrees, bool walk)
    {
        if (!HasState) return null;
        var wire = new WireCommand(_nextSequence++, command.Axes, command.YawDegrees, pitchDegrees, command.Sprint, walk);
        _history.Add(wire);
        if (_history.Count > HistoryLimit) _history.RemoveAt(0);
        PreviousPredicted = Predicted;
        Predicted = _simulation.Step(Predicted, ServerPlayers.ToCommand(wire), wire.PitchDegrees, wire.Walk);
        return Batch(RedundantCommands);
    }

    /// <summary>
    /// An input batch with the newest <paramref name="count"/> unacknowledged commands (at most the protocol limit), or
    /// null when there are none. A client that ran several ticks in one frame sends one batch covering all of them.
    /// </summary>
    public InputBatchPacket? Batch(int count)
    {
        count = Math.Min(Math.Min(count, Protocol.MaxCommandsPerBatch), _history.Count);
        if (count <= 0) return null;
        return new InputBatchPacket(ConnectionGeneration, _newestTick ?? 0, _history.GetRange(_history.Count - count, count), Held);
    }

    /// <summary>Advances the estimated server clock by real time between snapshots.</summary>
    public void AdvanceClock(double seconds)
    {
        if (seconds <= 0 || _newestTick == null) return;
        double ticks = seconds * PlayerSimulation.TickRate;
        double pull = Math.Clamp(_error, -ticks * ClockRate, ticks * ClockRate);
        _error -= pull;
        _lead += ticks - pull;
        _delay.Update(_lead, ticks);
    }

    /// <summary>Applies a snapshot of this connection; older or duplicate snapshots are ignored.</summary>
    public void OnSnapshot(PlayerSnapshotPacket snapshot)
    {
        if (snapshot.ConnectionGeneration != ConnectionGeneration) return;
        if (_newestTick is { } newest)
        {
            if (!Sequence.After(snapshot.ServerTick, newest)) return;
            // Re-base the clock on the new snapshot; jump when far off.
            _lead -= Sequence.Distance(snapshot.ServerTick, newest);
            if (Math.Abs(_lead) > 30) _lead = 0;
            _error = _lead * 0.3; // A single packet says little: it may just have been quick or slow.
        }
        else _lead = 0;
        _newestTick = snapshot.ServerTick;

        foreach (var state in snapshot.Players)
        {
            if (state.PlayerId == LocalPlayerId) Reconcile(state, snapshot.AckedInputSequence);
            // Someone unknown has left, or the list with them is still on its way.
            else if (_here?.Contains(state.PlayerId) != false) Remember(snapshot.ServerTick, state);
        }
    }

    // Who is on the server; null until the first list.
    private HashSet<int>? _here;

    /// <summary>Takes the list of everyone on the server: those who are missing in it have left.</summary>
    public void OnPlayers(PlayerListPacket list)
    {
        if (list.ConnectionGeneration != ConnectionGeneration) return;
        _here = list.Players.Select(p => p.PlayerId).ToHashSet();
        foreach (int gone in _remote.Keys.Where(id => !_here.Contains(id)).ToList()) _remote.Remove(gone);
    }

    private void Reconcile(in PlayerState state, uint? ack)
    {
        var authoritative = new PlayerSimState(state.Position, state.VerticalVelocity, state.OnGround, state.YawDegrees, state.PitchDegrees, state.Walking);
        if (ack is { } acked) _history.RemoveAll(c => !Sequence.After(c.Sequence, acked));
        if (!HasState || state.Epoch != _epoch)
        {
            // First state or a teleport: start over from the server's state.
            HasState = true;
            _epoch = state.Epoch;
            _history.Clear();
            LastCorrection = 0;
            Predicted = PreviousPredicted = authoritative;
            return;
        }
        // Before the server processed any command, its state is the spawn: replay everything sent so far.
        var replayed = authoritative;
        foreach (var command in _history)
            replayed = _simulation.Step(replayed, ServerPlayers.ToCommand(command), command.PitchDegrees, command.Walk);
        var before = WorldWrap.NearestImage(Predicted.Feet, replayed.Feet);
        LastCorrection = Vector3.Distance(replayed.Feet, before);
        // The previous tick moves by the same correction, so drawing between the two stays smooth.
        PreviousPredicted = PreviousPredicted with { Feet = PreviousPredicted.Feet + (replayed.Feet - before) };
        // Keep the view the player is steering with; only the body follows the server.
        Predicted = replayed with { YawDegrees = Predicted.YawDegrees, PitchDegrees = Predicted.PitchDegrees };
    }

    private void Remember(uint tick, in PlayerState state)
    {
        if (!_remote.TryGetValue(state.PlayerId, out var history)) _remote[state.PlayerId] = history = new();
        if (history.Count > 0 && history[^1].State.Epoch != state.Epoch) history.Clear();
        history.Add((tick, state));
        if (history.Count > RemoteHistory) history.RemoveAt(0);
    }

    /// <summary>Other players at the interpolation render time (server time minus the delay).</summary>
    public IReadOnlyList<PlayerState> RemotePlayers()
    {
        if (_newestTick is not { } newest) return [];
        double renderTick = _lead - _delay.Ticks; // relative to the newest snapshot tick
        var result = new List<PlayerState>(_remote.Count);
        foreach (var history in _remote.Values)
        {
            if (history.Count == 0) continue;
            result.Add(Sample(history, newest, renderTick));
        }
        return result;
    }

    private static PlayerState Sample(List<(uint Tick, PlayerState State)> history, uint newestTick, double t)
    {
        // All ticks relative to the newest snapshot, so wraparound does not matter.
        if (t >= Sequence.Distance(history[^1].Tick, newestTick)) return history[^1].State; // Newer than any sample: hold, never extrapolate.
        for (int i = history.Count - 1; i > 0; i--)
        {
            double a = Sequence.Distance(history[i - 1].Tick, newestTick), b = Sequence.Distance(history[i].Tick, newestTick);
            if (t < a) continue;
            float f = b > a ? (float)((t - a) / (b - a)) : 1;
            var from = history[i - 1].State;
            var to = history[i].State;
            return to with
            {
                Position = Vector3.Lerp(WorldWrap.NearestImage(from.Position, to.Position), to.Position, f),
                YawDegrees = LerpAngle(from.YawDegrees, to.YawDegrees, f),
                PitchDegrees = from.PitchDegrees + (to.PitchDegrees - from.PitchDegrees) * f,
            };
        }
        return history[0].State; // Older than the history: the oldest known state.
    }

    private static float LerpAngle(float from, float to, float f)
    {
        float delta = ((to - from) % 360 + 540) % 360 - 180;
        return PlayerSimulation.WrapYaw(from + delta * f);
    }
}
