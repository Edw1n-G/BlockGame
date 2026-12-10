using System.Text;
using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>
/// The server's block edits on disk: a small binary file with a block-name table, so the file stays valid when block
/// ids shift (new content). Written to a temporary file and moved into place, so a crash never leaves half a file.
/// Unknown block names are skipped on load.
/// </summary>
public static class EditStore
{
    private const uint Magic = 0x45434544; // "DECE"
    private const int Version = 1;

    public static void Save(string path, IEnumerable<BlockChange> edits, Func<ushort, string?> nameOf)
    {
        var list = edits.ToList();
        var names = new List<string>();
        var index = new Dictionary<ushort, int>();
        foreach (var e in list)
            if (!index.ContainsKey(e.Block)) { index[e.Block] = names.Count; names.Add(nameOf(e.Block) ?? ""); }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var w = new BinaryWriter(stream, Encoding.UTF8))
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write(names.Count);
            foreach (string name in names) w.Write(name);
            w.Write(list.Count);
            foreach (var e in list)
            {
                w.Write(e.X);
                w.Write(e.Y);
                w.Write(e.Z);
                w.Write(index[e.Block]);
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads saved edits; an absent file is no edits. Throws <see cref="InvalidDataException"/> for a broken file.</summary>
    public static List<BlockChange> Load(string path, Func<string, ushort?> idOf)
    {
        var result = new List<BlockChange>();
        if (!File.Exists(path)) return result;
        try
        {
            using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (r.ReadUInt32() != Magic || r.ReadInt32() != Version) throw new InvalidDataException($"{path} is not an edit file of this version");
            int nameCount = r.ReadInt32();
            if (nameCount is < 0 or > 65536) throw new InvalidDataException($"{path}: bad name count");
            var ids = new ushort?[nameCount];
            for (int i = 0; i < nameCount; i++) ids[i] = idOf(r.ReadString());
            int count = r.ReadInt32();
            if (count < 0) throw new InvalidDataException($"{path}: bad edit count");
            for (int i = 0; i < count; i++)
            {
                int x = r.ReadInt32(), y = r.ReadInt32(), z = r.ReadInt32(), name = r.ReadInt32();
                if ((uint)name >= (uint)nameCount) throw new InvalidDataException($"{path}: bad name index");
                if (ids[name] is { } id) result.Add(new BlockChange(x, y, z, id));
            }
        }
        catch (EndOfStreamException) { throw new InvalidDataException($"{path} is cut off"); }
        return result;
    }
}
