using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Networking;

/// <summary>
/// The NPCs of a server: one <see cref="NpcPopulation"/> around all players, run on the server's tick, so everyone
/// meets the same characters. Each player gets those around them in snapshots; punches are checked like those between
/// players (<see cref="ServerCombat"/>) and go out to everyone. Owner-thread only.
/// </summary>
public sealed class ServerNpcs
{
    /// <summary>Snapshots go out every this many ticks (10 per second at 60 Hz): strolling needs less than players do.</summary>
    public const int SnapshotEveryTicks = 6;
    /// <summary>Players hear of NPCs this near; a little farther than they are removed at, so that they do not flicker there.</summary>
    public const float ViewDistance = NpcPopulation.DespawnDistance + 8;

    private readonly NpcPopulation _population;
    private readonly ServerPlayers _players;
    private readonly ServerCombat _combat;
    private readonly Dictionary<CharacterModel, byte> _kinds = [];
    private readonly string[] _names;
    private readonly List<Vector3> _feet = [];
    private readonly List<bool> _food = [];
    private readonly Func<ushort, bool>? _isFood;
    private readonly Func<ushort, string?>? _nameOf;
    private readonly List<(int Attacker, int Npc)> _hits = [];

    public ServerNpcs(NpcPopulation population, ServerPlayers players, ServerCombat combat, Func<ushort, bool>? isFood = null,
        Func<ushort, string?>? nameOf = null)
    {
        _nameOf = nameOf;
        _isFood = isFood;
        _population = population;
        _players = players;
        _combat = combat;
        foreach (var kind in population.Kinds.Take(Protocol.MaxNpcKinds)) _kinds[kind] = (byte)_kinds.Count;
        _names = _kinds.Keys.Select(k => k.Name).ToArray();
    }

    public int Count => _population.Npcs.Count;

    /// <summary>Lets the NPCs live for one tick around <paramref name="players"/>; without players there are none.</summary>
    public void Advance(double seconds, IEnumerable<ConnectedPlayer> players)
    {
        _feet.Clear();
        _food.Clear();
        foreach (var player in players)
            if (_players.StateOf(player.PlayerId) is { } state)
            {
                _feet.Add(state.Feet);
                _food.Add(_isFood?.Invoke(_players.HeldBy(player.PlayerId)) ?? false);
            }
        _population.Update((float)seconds, _feet, _food);
        _population.Entities.Tick((float)seconds);
    }

    /// <summary>Tells a joining player that the server has the NPCs, and which kinds.</summary>
    public NpcKindsPacket KindsFor(ConnectedPlayer player) => new(player.ConnectionGeneration, _names);

    // What each player has been told about homes; a player who joins again has a new generation and hears it again.
    private readonly Dictionary<(int Player, uint Generation), HashSet<int>> _told = [];

    /// <summary>The homes of the residents in a snapshot that its receiver has not heard of yet; null when there are none.</summary>
    public NpcHomesPacket? HomesFor(ConnectedPlayer viewer, NpcSnapshotPacket snapshot)
    {
        var key = (viewer.PlayerId, viewer.ConnectionGeneration);
        if (!_told.TryGetValue(key, out var told)) _told[key] = told = [];
        var shown = snapshot.Npcs.Select(n => n.Id).ToHashSet();
        var homes = _population.Npcs.Where(n => n.House != null && shown.Contains(n.Id) && !told.Contains(n.Id))
            .Take(Protocol.MaxNpcHomes).Select(n => (n.Id, n.House!.Value.Seed)).ToList();
        foreach (var (npc, _) in homes) told.Add(npc);
        return homes.Count == 0 ? null : new NpcHomesPacket(viewer.ConnectionGeneration, homes);
    }

    public void Forget(ConnectedPlayer player) => _told.Remove((player.PlayerId, player.ConnectionGeneration));

    /// <summary>The NPCs around a player, the nearest ones when there are too many for one packet.</summary>
    public NpcSnapshotPacket SnapshotFor(ConnectedPlayer viewer)
    {
        var near = new List<(float Distance, WireNpc Npc)>();
        if (_players.StateOf(viewer.PlayerId) is { } state)
            foreach (var npc in _population.Npcs)
            {
                var feet = npc.Body.Position;
                var there = WorldWrap.NearestImage(feet, state.Feet);
                float distance = new Vector2(there.X - state.Feet.X, there.Z - state.Feet.Z).Length();
                if (distance <= ViewDistance && _kinds.TryGetValue(npc.Animator.Model, out byte kind))
                    near.Add((distance, new WireNpc(npc.Id, kind, feet, npc.Yaw, npc.Action, (byte)Math.Clamp(npc.Health, 0, 255), npc.KnockedOut, npc.HasProduct)));
            }
        if (near.Count > Protocol.MaxNpcsPerSnapshot)
        {
            near.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            near.RemoveRange(Protocol.MaxNpcsPerSnapshot, near.Count - Protocol.MaxNpcsPerSnapshot);
        }
        return new NpcSnapshotPacket(viewer.ConnectionGeneration, _players.Tick, near.ConvertAll(n => n.Npc));
    }

    public void Admit(ConnectedPlayer sender, NpcHitPacket packet)
    {
        if (sender.ConnectionGeneration != packet.ConnectionGeneration || _players.StateOf(sender.PlayerId) is not { } attacker) return;
        // It may have gone, or fallen over, while the packet was on its way.
        if (_population.Npcs.FirstOrDefault(n => n.Id == packet.NpcId) is not { KnockedOut: false } npc) return;
        if (!Reaches(sender, attacker, npc)) return;
        if (npc.Hit(WorldWrap.NearestImage(attacker.Eye, npc.Body.Position), Damage)) _hits.Add((sender.PlayerId, npc.Id));
    }

    public void Admit(ConnectedPlayer sender, NpcFeedPacket packet)
    {
        if (sender.ConnectionGeneration != packet.ConnectionGeneration || _players.StateOf(sender.PlayerId) is not { } giver) return;
        if (_population.Npcs.FirstOrDefault(n => n.Id == packet.NpcId) is not { } npc) return;
        ushort held = _players.HeldBy(sender.PlayerId);
        bool takes = npc.Animator.Model.Npc.Product?.Tool is { } tool && _nameOf?.Invoke(held) == tool;
        if (!takes && _isFood?.Invoke(held) != true || !Reaches(sender, giver, npc)) return;
        if (takes) npc.TakeProduct();
        else npc.Feed();
    }

    // A hand reaches as far, and is as quick, as a fist.
    private bool Reaches(ConnectedPlayer player, in PlayerSimState state, Npc npc)
    {
        var body = npc.Animator.Model.Body;
        float reach = MathF.Max(body.Front, body.Back) - CharacterBody.Person.Front;
        return _combat.Lands(player.PlayerId, state.Eye, npc.Body.Position + new Vector3(0, body.Height / 2, 0), MathF.Max(0, reach));
    }

    /// <summary>What one punch takes from an NPC (hits).</summary>
    public const float Damage = 1;

    /// <summary>Hits counted since the last call.</summary>
    public List<(int Attacker, int Npc)> Drain()
    {
        var hits = new List<(int, int)>(_hits);
        _hits.Clear();
        return hits;
    }
}
