using System.Collections.Concurrent;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Societies;

/// <summary>A building a settlement put up itself.</summary>
/// <param name="Kind">Its number in <see cref="SocietyRules.Buildings"/>.</param>
/// <param name="Path">Ground heights of the path that was laid to it.</param>
public sealed record OwnBuilding(int Kind, StructureSite Site, IReadOnlyDictionary<(int X, int Z), int> Path);

/// <summary>
/// Gives the numbers of the ledgers a place in the world. What a settlement built since its first day gets a spot
/// (<see cref="BuildingGround"/>) and joins the buildings of the world (<see cref="StructurePlacement.Add"/>), so every
/// chunk generated from then on holds it, near and far, without any being loaded. What is being built is shown in stages.
/// Compares what stands with what the ledger says, so nothing is lost when a round is missed; where there is no room, a
/// building stays a number and is tried again days later. Works in jobs that need nothing from each other.
/// </summary>
public sealed class SettlementBuildings
{
    private const int PlacesPerJob = 8;
    // After a long night a settlement does not appear all at once, and no job takes long.
    private const int MostPerPass = 3;
    private const int RetryRounds = 3 * SocietyRounds.RoundsPerDay;

    private readonly SocietyRounds _rounds;
    private readonly SocietyRules _rules;
    private readonly StructurePlacement _placement;
    private readonly BuildingGround _ground;
    private readonly Func<StructureSite, bool> _leaves;
    private readonly Func<IJob, bool> _enqueue;
    private readonly Own[] _own;
    private readonly ConcurrentQueue<OwnBuilding> _changes = new();
    private int _jobsLeft, _seen = -1;
    private volatile bool _more;

    // What belongs to one settlement. Changed by one job at a time, under its own lock, as it is saved meanwhile.
    private sealed class Own
    {
        public readonly List<OwnBuilding> Buildings = [];
        public readonly Dictionary<int, int> NoRoomUntil = [];
        public BuildingGround.Middle? Middle;
        public bool LookedForMiddle;
    }

    /// <param name="leaves">Whether a building may go up or change there; false where it would cost a player something.</param>
    /// <param name="enqueue">Gives a job to the workers; false when they take no more.</param>
    public SettlementBuildings(SocietyRounds rounds, StructurePlacement placement, TerrainGenerator terrain, Func<StructureSite, bool> leaves, Func<IJob, bool> enqueue)
    {
        (_rounds, _rules, _placement, _leaves, _enqueue) = (rounds, rounds.Rules, placement, leaves, enqueue);
        _ground = new(placement, terrain);
        _own = [.. rounds.Settlements.Select(_ => new Own())];
    }

    public IReadOnlyList<Settlement> Settlements => _rounds.Settlements;

    /// <summary>What a settlement built since its first day, oldest first.</summary>
    public IReadOnlyList<OwnBuilding> Of(int settlement)
    {
        var own = _own[settlement];
        lock (own) return [.. own.Buildings];
    }

    /// <summary>Whether places are being looked for.</summary>
    public bool Busy => Volatile.Read(ref _jobsLeft) > 0;

    /// <summary>Whether all buildings the ledgers had at the last look stand, or found no room.</summary>
    internal bool IsDone => !Busy && !_more && _seen == _rounds.Round;

    /// <summary>A building that looks different since the last call, at one of its stages, for the chunks that exist already.</summary>
    public bool TryTakeChanged(out OwnBuilding building) => _changes.TryDequeue(out building!);

    /// <summary>Looks at all settlements once in the background if a round has passed. Call on the tick.</summary>
    public void Update()
    {
        if (Busy || _rounds.Busy) return;
        int round = _rounds.Round;
        if (round == _seen && !_more) return;
        (_seen, _more) = (round, false);
        int jobs = (_own.Length + PlacesPerJob - 1) / PlacesPerJob;
        Volatile.Write(ref _jobsLeft, jobs);
        for (int i = 0; i < jobs; i++)
            if (!_enqueue(new Part(this, i * PlacesPerJob))) return; // The world is closing.
    }

    private sealed class Part(SettlementBuildings buildings, int first) : IJob
    {
        public void Execute(JobContext context)
        {
            try
            {
                for (int i = first; i < Math.Min(first + PlacesPerJob, buildings._own.Length); i++) buildings.Look(i);
            }
            finally { Interlocked.Decrement(ref buildings._jobsLeft); }
        }
    }

    private void Look(int settlement)
    {
        var place = _rounds.Settlements[settlement];
        int[] built;
        int project, round;
        float done = 0;
        lock (place.Gate)
        {
            built = [.. place.Ledger.Built];
            (project, round) = (place.Ledger.Project, place.Round);
            if (project >= 0) done = 1 - place.Ledger.WorkLeft / _rules.Buildings[project].Effort;
        }
        var own = _own[settlement];
        lock (own)
        {
            int left = MostPerPass;
            for (int kind = 0; kind < built.Length; kind++)
                while (built[kind] - place.Founded[kind] > own.Buildings.Count(b => b.Kind == kind && b.Site.IsComplete))
                {
                    if (left == 0)
                    {
                        _more = true;
                        return;
                    }
                    if (!Finish(place, own, kind, built, round)) break;
                    left--;
                }
            if (project < 0 || _rules.Buildings[project].Replaces >= 0) return;
            int site = own.Buildings.FindIndex(b => !b.Site.IsComplete);
            if (site < 0) Begin(place, own, project, 1, round);
            else if (own.Buildings[site] is var begun && begun.Kind == project && StageOf(begun.Site.Structure, done) is var stage && stage > begun.Site.Layers)
                Put(own, site, begun.Site with { Layers = stage });
        }
    }

    // One more of a kind is complete: the one that was being built, one made out of an older one, or, if neither has a place, a new one.
    private bool Finish(Settlement place, Own own, int kind, int[] built, int round)
    {
        int site = own.Buildings.FindIndex(b => b.Kind == kind && !b.Site.IsComplete);
        if (site >= 0) return Put(own, site, own.Buildings[site].Site with { Layers = int.MaxValue });
        int before = _rules.Buildings[kind].Replaces;
        if (before >= 0 && own.Buildings.Count(b => b.Kind == before) > Math.Max(0, built[before] - place.Founded[before]))
        {
            site = own.Buildings.FindIndex(b => b.Kind == before);
            var old = own.Buildings[site].Site;
            // It keeps its place and turn; another size would not fit between its neighbours.
            var look = LookOf(place, own, kind, old.Seed);
            if (look is null || look.Definition.SizeX != old.Structure.Definition.SizeX || look.Definition.SizeZ != old.Structure.Definition.SizeZ) return false;
            return Put(own, site, old with { Structure = look }, kind);
        }
        return Begin(place, own, kind, int.MaxValue, round);
    }

    // Under the lock of its settlement.
    private bool Put(Own own, int index, StructureSite site, int kind = -1)
    {
        if (!_leaves(site) || !_placement.Add(site)) return false;
        var now = own.Buildings[index] with { Site = site };
        _changes.Enqueue(own.Buildings[index] = kind < 0 ? now : now with { Kind = kind });
        return true;
    }

    private bool Begin(Settlement place, Own own, int kind, int layers, int round)
    {
        if (own.NoRoomUntil.GetValueOrDefault(kind) > round) return false;
        ulong roll = TerrainGenerator.TreeHash(place.Index * 7919 + kind, place.X + own.Buildings.Count * 31, place.Z);
        if (LookOf(place, own, kind, roll) is not { } look || own.Middle is not { } middle) return false;
        // A city fills the gaps along its streets before it grows in front of the walls.
        var spot = (_rules.Buildings[kind].City is { } use ? _ground.FindLot(middle, use, roll, _leaves) : null) ?? _ground.Find(middle, look, roll, _leaves);
        if (spot is null)
        {
            own.NoRoomUntil[kind] = round + RetryRounds;
            return false;
        }
        var site = spot.Site with { Layers = layers };
        // Another settlement was faster: again after the next round.
        if (!_placement.Add(site, spot.Path)) return false;
        var building = new OwnBuilding(kind, site, spot.Path);
        own.Buildings.Add(building);
        _changes.Enqueue(building);
        return true;
    }

    private Structure? LookOf(Settlement place, Own own, int kind, ulong roll)
    {
        if (!own.LookedForMiddle) (own.Middle, own.LookedForMiddle) = (_ground.MiddleOf(place.X, place.Z), true);
        if (own.Middle is not { } middle) return null;
        var looks = _rules.Buildings[kind].Look;
        // An outpost has its own houses, and nobody else lives in them. Those of a city stand only on its streets.
        Structure[] all = [.. _placement.Structures.Where(s => s.Definition.City is null && (!s.Definition.Inhabited || s.Definition.Outpost == (place.Kind == PlaceKind.Outpost)))];
        Structure[] fit = looks.Contains(Building.HomeLook) ? VillagePlanner.Homes(all, middle.Biome) : [.. all.Where(s => looks.Contains(s.Definition.Name))];
        // Those of the land if there are any.
        var home = VillagePlanner.HomeLike(all, middle.Biome);
        if (fit.Any(s => s.Definition.Biomes.Contains(home))) fit = [.. fit.Where(s => s.Definition.Biomes.Contains(home))];
        return fit.Length == 0 ? null : fit[(int)((roll >> 40) % (ulong)fit.Length)];
    }

    // First the ground is made even, then there are walls, then only the roof's top is missing.
    private static int StageOf(Structure look, float done)
    {
        int height = look.Definition.SizeY;
        // Three layers of a house hold the whole door.
        return height <= 3 || done < 0.3f ? 1 : done < 0.65f ? Math.Min(3, height - 1) : Math.Max(3, height - 2);
    }

    /// <summary>What was saved, into a world that starts: chunks do not exist yet. What a mod took away is left out.</summary>
    internal void Restore(int settlement, OwnBuilding building)
    {
        if (_placement.Add(building.Site, building.Path)) _own[settlement].Buildings.Add(building);
    }
}
