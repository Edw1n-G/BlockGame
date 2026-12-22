using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>
/// The server's tree changes on disk, next to the block edits, in the order they happened. Written to a temporary file
/// and moved into place, so a crash never leaves half a file.
/// </summary>
public static class TreeStore
{
    private const uint Magic = 0x45455254; // "TREE"
    private const int Version = 1;

    /// <summary>The tree file that belongs to an edits file.</summary>
    public static string PathFor(string editsFile) => editsFile + ".trees.bin";

    public static void Save(string path, IReadOnlyList<TreeEvent> events)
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
                w.Write(e.X);
                w.Write(e.Y);
                w.Write(e.Z);
                w.Write(e.Value);
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads saved changes; an absent file is none. Throws <see cref="InvalidDataException"/> for a broken file.</summary>
    public static List<TreeEvent> Load(string path)
    {
        var result = new List<TreeEvent>();
        if (!File.Exists(path)) return result;
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            if (r.ReadUInt32() != Magic || r.ReadInt32() != Version) throw new InvalidDataException($"{path} is not a tree file of this version");
            int count = r.ReadInt32();
            if (count < 0) throw new InvalidDataException($"{path}: bad change count");
            for (int i = 0; i < count; i++)
            {
                var kind = (TreeEventKind)r.ReadByte();
                if (kind is not (TreeEventKind.Cut or TreeEventKind.Plant)) throw new InvalidDataException($"{path}: bad kind of change");
                result.Add(new TreeEvent(kind, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32()));
            }
        }
        catch (EndOfStreamException) { throw new InvalidDataException($"{path} is cut off"); }
        return result;
    }
}
