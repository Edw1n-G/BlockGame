using System.Numerics;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's authority over what is in the chests, so two players never take the same thing. It answers every
/// request, also a refused one, with the contents and gives back what it did not take, since the sender's inventory is
/// kept by the sender. Everyone who last looked into the same chest hears of a change. Owner-thread only.
/// </summary>
public sealed class ServerChests(Chests chests, Func<int, int, int, bool> isChest, int blockCount, Func<int, PlayerSimState?> stateOf)
{
    /// <summary>Furthest a chest may be from the player's eyes.</summary>
    public const float MaxReach = 12f;
    /// <summary>Sustained requests per second per player; bursts up to <see cref="Burst"/>.</summary>
    public const float MovesPerSecond = 20f, Burst = 40f;

    private readonly Dictionary<int, (int X, int Y, int Z)> _viewing = new();
    private readonly Dictionary<int, (float Tokens, double At)> _buckets = new();
    private readonly List<(int PlayerId, ChestContentsPacket Packet)> _answers = new();
    private double _now;

    public Chests Chests => chests;
    public long Rejected { get; private set; }

    /// <summary>Advances the clock the rate limit uses.</summary>
    public void Advance(double seconds) => _now += Math.Max(0, seconds);

    public void Admit(ConnectedPlayer sender, ChestMovePacket move)
    {
        if (stateOf(sender.PlayerId) is not { } state) return;
        var (x, y, z) = (move.X, move.Y, move.Z);
        var bucket = _buckets.TryGetValue(sender.PlayerId, out var b) ? b : (Burst, _now);
        float tokens = Math.Min(Burst, bucket.Item1 + (float)(_now - bucket.Item2) * MovesPerSecond);
        // The distance comes first: looking up a block can generate terrain.
        bool ok = tokens >= 1 && move.Block < blockCount && Vector3.Distance(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f), state.Eye) <= MaxReach && isChest(x, y, z);
        _buckets[sender.PlayerId] = (ok ? tokens - 1 : tokens, _now);
        if (!ok)
        {
            Rejected++;
            Answer(sender.PlayerId, x, y, z, [], move.Amount > 0 ? [(move.Block, move.Amount)] : []);
            return;
        }
        _viewing[sender.PlayerId] = (x, y, z);
        int given = move.Amount > 0 ? move.Amount - chests.Put(x, y, z, move.Block, move.Amount) : chests.Take(x, y, z, move.Block, -move.Amount);
        var contents = chests.At(x, y, z).Items;
        Answer(sender.PlayerId, x, y, z, contents, given > 0 ? [(move.Block, given)] : []);
        if (move.Amount != 0) TellOthers(sender.PlayerId, x, y, z, contents);
    }

    /// <summary>A player is about to break the chest at a block: they get what is in it.</summary>
    public void Break(int playerId, int x, int y, int z)
    {
        var all = chests.Empty(x, y, z);
        if (all.Count > 0) Answer(playerId, x, y, z, [], all);
        TellOthers(playerId, x, y, z, []);
    }

    private void TellOthers(int playerId, int x, int y, int z, IReadOnlyList<(ushort, int)> contents)
    {
        foreach (var (viewer, cell) in _viewing)
            if (viewer != playerId && cell == (x, y, z)) Answer(viewer, x, y, z, contents, []);
    }

    // The generation is filled in when it is sent.
    private void Answer(int playerId, int x, int y, int z, IReadOnlyList<(ushort, int)> contents, IReadOnlyList<(ushort, int)> given) =>
        _answers.Add((playerId, new ChestContentsPacket(0, x, y, z, contents, given)));

    public void Remove(int playerId)
    {
        _viewing.Remove(playerId);
        _buckets.Remove(playerId);
    }

    /// <summary>The answers since the last call, each for one player.</summary>
    public List<(int PlayerId, ChestContentsPacket Packet)> Drain()
    {
        var answers = new List<(int, ChestContentsPacket)>(_answers);
        _answers.Clear();
        return answers;
    }
}
