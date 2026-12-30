using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Societies;

/// <summary>
/// What settlements built and how the player last saw them, on disk beside <see cref="SocietyStore"/>. The two files need
/// not be of the same moment: what the ledgers have and has no place yet gets one. Buildings and structures are saved by name.
/// </summary>
public static class BuildingStore
{
    /// <summary>Name in a world folder.</summary>
    public const string FileName = "settlement_buildings.bin";
    private const int Magic = 0x444C4942, Version = 1, Most = 1 << 20;

    public static void Save(string path, SocietyRules rules, SettlementBuildings buildings, Visits visits) => SafeFile.Write(path, stream =>
    {
        using var to = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        to.Write(Magic);
        to.Write(Version);
        to.Write(rules.Buildings.Count);
        foreach (var kind in rules.Buildings) to.Write(kind.Id);
        to.Write(buildings.Settlements.Count);
        for (int i = 0; i < buildings.Settlements.Count; i++)
        {
            var own = buildings.Of(i);
            to.Write(own.Count);
            foreach (var (kind, site, ways) in own)
            {
                to.Write(kind);
                to.Write(site.Structure.Definition.Name);
                to.Write(site.X);
                to.Write(site.FloorY);
                to.Write(site.Z);
                to.Write((byte)site.Turns);
                to.Write(site.Seed);
                to.Write(site.Layers);
                to.Write(ways.Count);
                foreach (var ((x, z), y) in ways)
                {
                    to.Write(x);
                    to.Write(y);
                    to.Write(z);
                }
            }
        }
        to.Write(visits.Last.Count);
        foreach (var (settlement, visit) in visits.Last)
        {
            to.Write(settlement);
            to.Write(visit.Round);
            to.Write(visit.People);
            foreach (int count in visit.Built) to.Write(count);
            to.Write(visit.Tools);
        }
    });

    /// <summary>
    /// Puts what was saved into a world that starts, before its first chunk is made. Nothing happens without a file; throws
    /// <see cref="InvalidDataException"/> for a broken one or one of another planet.
    /// </summary>
    public static void Load(string path, SocietyRules rules, IReadOnlyList<Structure> structures, SettlementBuildings buildings, Visits visits)
    {
        // Read whole before anything is put up, so that half a file changes nothing.
        var read = SafeFile.Read(path, stream =>
        {
            using var from = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            return Read(from, rules, structures, buildings.Settlements.Count);
        });
        foreach (var (settlement, building) in read?.Buildings ?? []) buildings.Restore(settlement, building);
        foreach (var (settlement, visit) in read?.Visits ?? []) visits.Restore(settlement, visit);
    }

    private sealed record Loaded(List<(int, OwnBuilding)> Buildings, List<(int, Visit)> Visits);

    private static Loaded Read(BinaryReader from, SocietyRules rules, IReadOnlyList<Structure> structures, int settlements)
    {
        if (from.ReadInt32() != Magic || from.ReadInt32() != Version) throw new InvalidDataException("not a file of buildings");
        int[] kinds = new int[Count()];
        for (int i = 0; i < kinds.Length; i++) kinds[i] = rules.BuildingAt(from.ReadString());
        if (from.ReadInt32() != settlements) throw new InvalidDataException("the buildings of another planet");
        var byName = structures.ToDictionary(s => s.Definition.Name);
        var all = new Loaded([], []);
        for (int settlement = 0; settlement < settlements; settlement++)
            for (int left = Count(); left > 0; left--)
            {
                int kind = Kind();
                string name = from.ReadString();
                var (x, floor, z, turns, seed, layers) = (from.ReadInt32(), from.ReadInt32(), from.ReadInt32(), from.ReadByte() & 3, from.ReadUInt64(), from.ReadInt32());
                var path = new Dictionary<(int, int), int>();
                for (int cells = Count(); cells > 0; cells--)
                {
                    int cellX = from.ReadInt32(), y = from.ReadInt32();
                    path[(cellX, from.ReadInt32())] = y;
                }
                if (kind >= 0 && byName.TryGetValue(name, out var structure)) all.Buildings.Add((settlement, new(kind, new StructureSite(structure, x, floor, z, turns, seed) { Layers = layers }, path)));
            }
        for (int left = Count(); left > 0; left--)
        {
            int settlement = from.ReadInt32(), round = from.ReadInt32();
            float people = from.ReadSingle();
            int[] built = new int[rules.Buildings.Count];
            foreach (int kind in kinds)
            {
                int count = from.ReadInt32();
                if (kind >= 0) built[kind] = count;
            }
            all.Visits.Add((settlement >= 0 && settlement < settlements ? settlement : throw new InvalidDataException("an unknown settlement"), new(round, people, built, from.ReadInt32())));
        }
        return all;

        int Count() => from.ReadInt32() is >= 0 and <= Most and var count ? count : throw new InvalidDataException("an impossible count");
        int Kind() => from.ReadInt32() is var kind && kind >= 0 && kind < kinds.Length ? kinds[kind] : throw new InvalidDataException("an unknown building");
    }
}
