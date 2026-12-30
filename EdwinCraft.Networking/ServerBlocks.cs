using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's authority over block edits. A player's edits are accepted when every block id exists and can stand in the world (tools cannot), each cell is
/// within <see cref="MaxEditReach"/> of the player's eyes on the server, and the player stays under
/// <see cref="EditsPerSecond"/> (a token bucket); accepted edits change the server's world, are kept for players who
/// join later and go out to everyone. A rejected edit is answered with the server's block for that cell, so the
/// sender's world snaps back. Owner-thread only.
/// </summary>
public sealed class ServerBlocks
{
    /// <summary>Furthest a changed cell may be from the player's eyes.</summary>
    public const float MaxEditReach = 12f;
    /// <summary>Furthest below the eyes a block may land: sand that is let go falls out of reach.</summary>
    public const float MaxDrop = MaxEditReach + FallingBlocks.MaxFall;
    /// <summary>Sustained edits per second per player; bursts up to <see cref="EditBurst"/>.</summary>
    public const float EditsPerSecond = 40f;
    public const float EditBurst = 80f;

    private readonly Func<int, int, int, ushort> _getBlock;
    private readonly Action<int, int, int, ushort> _setBlock;
    private readonly int _blockCount;
    private readonly Func<int, PlayerSimState?> _stateOf;
    private readonly Func<ushort, bool> _canStand;
    private readonly Dictionary<(int X, int Y, int Z), ushort> _edits = new();
    // Cells whose block changed, and cells per player that must be put right, since the last drain; the block is looked up
    // then. A cell that changed twice goes out once, and a correction never carries a block that was replaced since.
    private readonly HashSet<(int X, int Y, int Z)> _accepted = new();
    private readonly Dictionary<int, HashSet<(int X, int Y, int Z)>> _corrections = new();
    private readonly Dictionary<int, uint> _handled = new();
    private readonly Dictionary<int, (float Tokens, double At)> _buckets = new();
    private double _now;

    public ServerBlocks(Func<int, int, int, ushort> getBlock, Action<int, int, int, ushort> setBlock, int blockCount, Func<int, PlayerSimState?> stateOf, Func<ushort, bool>? canStand = null)
    {
        _getBlock = getBlock;
        _setBlock = setBlock;
        _blockCount = blockCount;
        _stateOf = stateOf;
        _canStand = canStand ?? (_ => true);
    }

    /// <summary>Cells changed since the server started.</summary>
    public int EditCount => _edits.Count;
    public long Rejected { get; private set; }

    /// <summary>Advances the clock the rate limit uses.</summary>
    public void Advance(double seconds) => _now += Math.Max(0, seconds);

    /// <summary>Raised with the player just before an accepted edit changes the world.</summary>
    public event Action<int, BlockChange>? Changing;

    /// <summary>Raised after a player's accepted or a restored edit changed the world.</summary>
    public event Action<BlockChange>? Changed;
    /// <summary>Raised after a player's accepted edit changed the world; not for restored edits and the server's own changes.</summary>
    public event Action<BlockChange>? Edited;

    /// <summary>A change the server makes by itself: kept and sent to everyone like an edit.</summary>
    public void Change(BlockChange change)
    {
        change = change with { X = WorldWrap.Block(change.X), Z = WorldWrap.Block(change.Z) };
        _setBlock(change.X, change.Y, change.Z, change.Block);
        _edits[(change.X, change.Y, change.Z)] = change.Block;
        _accepted.Add((change.X, change.Y, change.Z));
    }

    public void Admit(ConnectedPlayer sender, BlockEditsPacket packet)
    {
        _handled[sender.PlayerId] = HandledOf(sender.PlayerId) + (uint)packet.Changes.Count;
        if (_stateOf(sender.PlayerId) is not { } state) return;
        var eye = state.Eye;
        var bucket = _buckets.TryGetValue(sender.PlayerId, out var b) ? b : (EditBurst, _now);
        float tokens = Math.Min(EditBurst, bucket.Item1 + (float)(_now - bucket.Item2) * EditsPerSecond);
        foreach (var sent in packet.Changes)
        {
            // One name for each cell of a world without an end.
            var change = sent with { X = WorldWrap.Block(sent.X), Z = WorldWrap.Block(sent.Z) };
            var center = new Vector3(change.X + 0.5f, change.Y + 0.5f, change.Z + 0.5f);
            bool ok = change.Block < _blockCount && _canStand(change.Block) && InReach(center, eye, change.Block != 0) && tokens >= 1;
            if (ok)
            {
                tokens -= 1;
                Changing?.Invoke(sender.PlayerId, change);
                _setBlock(change.X, change.Y, change.Z, change.Block);
                _edits[(change.X, change.Y, change.Z)] = change.Block;
                _accepted.Add((change.X, change.Y, change.Z));
                Changed?.Invoke(change);
                Edited?.Invoke(change);
            }
            else
            {
                Rejected++;
                if (!_corrections.TryGetValue(sender.PlayerId, out var list)) _corrections[sender.PlayerId] = list = new();
                list.Add((change.X, change.Y, change.Z));
            }
        }
        _buckets[sender.PlayerId] = (tokens, _now);
    }

    private static bool InReach(Vector3 cell, Vector3 eye, bool canFall)
    {
        var offset = WorldWrap.NearestImage(cell, eye) - eye;
        if (canFall && offset.Y < 0 && offset.Y >= -MaxDrop) offset.Y = 0;
        return offset.Length() <= MaxEditReach;
    }

    public void Remove(int playerId)
    {
        _buckets.Remove(playerId);
        _corrections.Remove(playerId);
        _handled.Remove(playerId);
    }

    /// <summary>How many changes of this player were looked at so far, accepted or not.</summary>
    public uint HandledOf(int playerId) => _handled.GetValueOrDefault(playerId);

    /// <summary>Every changed cell and its block, for saving.</summary>
    public IEnumerable<BlockChange> Edits => _edits.Select(e => new BlockChange(e.Key.X, e.Key.Y, e.Key.Z, e.Value));

    /// <summary>Puts back saved edits (at startup): applied to the world and kept for joiners, not broadcast.</summary>
    public void Restore(IEnumerable<BlockChange> edits)
    {
        foreach (var e in edits)
        {
            if (e.Block >= _blockCount) continue;
            _setBlock(e.X, e.Y, e.Z, e.Block);
            _edits[(e.X, e.Y, e.Z)] = e.Block;
            Changed?.Invoke(e);
        }
    }

    /// <summary>Every edit so far, in packets, for a player who just joined.</summary>
    public IEnumerable<BlockChangesPacket> Backlog(ConnectedPlayer player) =>
        Packets(player.ConnectionGeneration, HandledOf(player.PlayerId), _edits.Select(e => new BlockChange(e.Key.X, e.Key.Y, e.Key.Z, e.Value)));

    /// <summary>Takes the cells changed since the last call (for everyone) and the corrections per player, with their blocks now.</summary>
    public (List<BlockChange> Accepted, Dictionary<int, List<BlockChange>> Corrections) Drain()
    {
        var accepted = _accepted.Select(Now).ToList();
        var corrections = _corrections.ToDictionary(c => c.Key, c => c.Value.Select(Now).ToList());
        _accepted.Clear();
        _corrections.Clear();
        return (accepted, corrections);

        BlockChange Now((int X, int Y, int Z) cell) => new(cell.X, cell.Y, cell.Z, _getBlock(cell.X, cell.Y, cell.Z));
    }

    /// <summary>Splits changes into packets of at most the protocol limit.</summary>
    public static IEnumerable<BlockChangesPacket> Packets(uint generation, uint handled, IEnumerable<BlockChange> changes)
    {
        foreach (var chunk in changes.Chunk(Protocol.MaxBlockChangesPerPacket))
            yield return new BlockChangesPacket(generation, handled, chunk);
    }
}
