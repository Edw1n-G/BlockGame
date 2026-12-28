using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Vegetation.Growth;

/// <summary>
/// A <see cref="TreeHistory"/> on disk: every change with its time, little-endian behind a version number. The times
/// are those of the world's clock, so save both together. A single-player world and a server use the same file.
/// </summary>
public static class TreeHistoryStore
{
    public const string FileName = "tree-history.bin";
    private const uint Magic = 0x48544345; // "ECTH"
    private const int Version = 1;

    public static void Save(TreeHistory history, string path) => SafeFile.Write(path, stream =>
    {
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write(history.Count);
        foreach (var change in history.Changes)
        {
            writer.Write((byte)change.Kind);
            writer.Write(change.X);
            writer.Write(change.Y);
            writer.Write(change.Z);
            writer.Write(change.Value);
            writer.Write(change.Height);
            writer.Write(change.Time);
        }
    });

    /// <summary>The saved history, an empty one when there is no file. Throws <see cref="InvalidDataException"/> when neither the file nor the version before it can be read.</summary>
    public static TreeHistory Load(string path) => SafeFile.Read(path, Read) ?? new TreeHistory();

    private static TreeHistory? Read(Stream stream)
    {
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != Magic || reader.ReadInt32() != Version) return null;
        var history = new TreeHistory();
        for (int left = reader.ReadInt32(); left > 0; left--)
        {
            var change = new TreeChange((TreeChangeKind)reader.ReadByte(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(),
                reader.ReadUInt32(), reader.ReadSingle(), reader.ReadDouble());
            if (!change.IsValid) throw new InvalidDataException("a tree change is broken");
            history.Apply(change);
        }
        return history;
    }
}
