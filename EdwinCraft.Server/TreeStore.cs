using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>
/// The server's tree changes on disk, next to the block edits, in the order they happened, the fruit that is off its tree, and how old planted trees are. Written to a temporary file
/// and moved into place, so a crash never leaves half a file.
/// </summary>
public static class TreeStore
{
    private const uint Magic = 0x45455254; // "TREE"
    private const int Version = 3;
    // Version 2 did not know how old planted trees are.
    private const int AgelessVersion = 2;
    // Version 1 ended after the changes, without picked fruit.
    private const int FruitlessVersion = 1;

    /// <summary>The tree file that belongs to an edits file.</summary>
    public static string PathFor(string editsFile) => editsFile + ".trees.bin";

    public static void Save(string path, IReadOnlyList<TreeEvent> events, IReadOnlyList<(TreeEvent Pick, float Seconds)> picked, IReadOnlyList<TreeEvent> ages)
    {
        string temp = path + ".tmp";
        using (var w = new BinaryWriter(File.Create(temp)))
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write(events.Count);
            foreach (var e in events)
            {
                w.Write((byte)e.Kind);
                WritePlace(e);
            }
            w.Write(picked.Count);
            foreach (var (pick, seconds) in picked)
            {
                WritePlace(pick);
                w.Write(seconds);
            }
            w.Write(ages.Count);
            foreach (var age in ages) WritePlace(age);

            void WritePlace(TreeEvent e)
            {
                w.Write(e.X);
                w.Write(e.Y);
                w.Write(e.Z);
                w.Write(e.Value);
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads saved changes; an absent file is none (picked fruit with the seconds it still needs). Throws <see cref="InvalidDataException"/> for a broken file.</summary>
    public static (List<TreeEvent> Events, List<(TreeEvent Pick, float Seconds)> Picked, List<TreeEvent> Ages) Load(string path)
    {
        var result = new List<TreeEvent>();
        var picked = new List<(TreeEvent, float)>();
        var ages = new List<TreeEvent>();
        if (!File.Exists(path)) return (result, picked, ages);
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            int version = 0;
            if (r.ReadUInt32() != Magic || (version = r.ReadInt32()) is not (Version or AgelessVersion or FruitlessVersion)) throw new InvalidDataException($"{path} is not a tree file of this version");
            int count = r.ReadInt32();
            if (count < 0) throw new InvalidDataException($"{path}: bad change count");
            for (int i = 0; i < count; i++)
            {
                var kind = (TreeEventKind)r.ReadByte();
                if (kind is not (TreeEventKind.Cut or TreeEventKind.Plant)) throw new InvalidDataException($"{path}: bad kind of change");
                result.Add(new TreeEvent(kind, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32()));
            }
            int fruits = version != FruitlessVersion ? r.ReadInt32() : 0;
            if (fruits < 0) throw new InvalidDataException($"{path}: bad fruit count");
            for (int i = 0; i < fruits; i++)
                picked.Add((new TreeEvent(TreeEventKind.Pick, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32()), r.ReadSingle()));
            int planted = version == Version ? r.ReadInt32() : 0;
            if (planted < 0) throw new InvalidDataException($"{path}: bad tree count");
            for (int i = 0; i < planted; i++)
                ages.Add(new TreeEvent(TreeEventKind.Age, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32()));
        }
        catch (EndOfStreamException) { throw new InvalidDataException($"{path} is cut off"); }
        return (result, picked, ages);
    }
}
