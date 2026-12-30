using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// The server's authority over what is in the chests, so two players never take the same thing. It answers every
/// request, also a refused one, with the contents and gives back what it did not take, since the sender's inventory is
/// kept by the sender. Everyone who last looked into the same chest hears of a change. Furnaces are chests that take
/// only what they can use and change what is in them. Owner-thread only.
/// </summary>
public sealed class ServerChests(Chests chests, Func<int, int, int, ushort> getBlock, ushort chest, int blockCount, Func<int, PlayerSimState?> stateOf,
    Furnaces? furnaces = null)
{
    /// <summary>Furthest a chest may be from the player's eyes.</summary>
    public const float MaxReach = 12f;
    /// <summary>Sustained requests per second per player; bursts up to <see cref="Burst"/>, so that a full chest can be emptied at once.</summary>
    public const float MovesPerSecond = 20f, Burst = 80f;

    private readonly Dictionary<int, (int X, int Y, int Z)> _viewing = new();
    private readonly Dictionary<int, (float Tokens, double At)> _buckets = new();
    private readonly List<(int PlayerId, ChestContentsPacket Packet)> _answers = new();
    private double _now;

    public Chests Chests => chests;
    public Furnaces? Furnaces => furnaces;
    public long Rejected { get; private set; }

    /// <summary>Advances the clock the rate limit uses.</summary>
    public void Advance(double seconds)
    {
        _now += Math.Max(0, seconds);
        furnaces?.Step((float)Math.Max(0, seconds));
    }

    /// <summary>Whether players can put things into the block.</summary>
    public bool Holds(ushort block) => block != 0 && (block == chest || furnaces?.IsFurnace(block) == true);

    /// <summary>Something else changed what is in a chest: tells everyone who looks into it.</summary>
    public void Refresh(int x, int y, int z) => TellOthers(-1, x, y, z, WireStack.Of(chests.At(x, y, z)));

    public void Admit(ConnectedPlayer sender, ChestMovePacket move)
    {
        if (stateOf(sender.PlayerId) is not { } state) return;
        var (x, y, z) = (WorldWrap.Block(move.X), move.Y, WorldWrap.Block(move.Z));
        var bucket = _buckets.TryGetValue(sender.PlayerId, out var b) ? b : (Burst, _now);
        float tokens = Math.Min(Burst, bucket.Item1 + (float)(_now - bucket.Item2) * MovesPerSecond);
        // The distance comes first: looking up a block can generate terrain.
        ushort container = 0;
        bool ok = tokens >= 1 && move.Block < blockCount && Vector3.Distance(WorldWrap.NearestImage(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f), state.Eye), state.Eye) <= MaxReach && Holds(container = getBlock(x, y, z));
        _buckets[sender.PlayerId] = (ok ? tokens - 1 : tokens, _now);
        if (!ok)
        {
            Rejected++;
            Answer(sender.PlayerId, x, y, z, [], move.Amount > 0 ? [(move.Block, move.Amount)] : []);
            return;
        }
        _viewing[sender.PlayerId] = (x, y, z);
        bool furnace = furnaces?.IsFurnace(container) == true;
        bool refused = furnace && move.Amount > 0 && !furnaces!.Smelting.Accepts(move.Block);
        // A furnace sorts by itself.
        int? slot = furnace && move.Amount > 0 || move.Slot == ChestMovePacket.AnySlot ? null : move.Slot;
        var given = refused ? new ItemStack(move.Block, move.Amount) : Chests.Move(chests.At(x, y, z), move.Block, move.Amount, slot);
        if (furnace) furnaces!.Wake(x, y, z);
        var contents = WireStack.Of(chests.At(x, y, z));
        Answer(sender.PlayerId, x, y, z, contents, given.IsEmpty ? [] : [(given.Item, given.Count)]);
        if (move.Amount != 0) TellOthers(sender.PlayerId, x, y, z, contents);
    }

    /// <summary>A player is about to break the chest at a block: they get what is in it.</summary>
    public void Break(int playerId, int x, int y, int z)
    {
        furnaces?.Remove(x, y, z);
        var all = chests.Empty(x, y, z);
        if (all.Count > 0) Answer(playerId, x, y, z, [], all);
        TellOthers(playerId, x, y, z, []);
    }

    private void TellOthers(int playerId, int x, int y, int z, IReadOnlyList<WireStack> contents)
    {
        foreach (var (viewer, cell) in _viewing)
            if (viewer != playerId && cell == (x, y, z)) Answer(viewer, x, y, z, contents, []);
    }

    // The generation is filled in when it is sent.
    private void Answer(int playerId, int x, int y, int z, IReadOnlyList<WireStack> contents, IReadOnlyList<(ushort, int)> given) =>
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
