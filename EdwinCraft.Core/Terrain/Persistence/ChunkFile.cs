using System.Text;
using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// Chunk file format, little-endian: magic "ECCH", format version, palette of block names,
/// then run-length pairs (palette index, run length) covering all 4096 blocks in storage order.
/// An empty palette marks an all-air chunk. Blocks nobody knows any more stay in the file by name.
/// </summary>
internal static class ChunkFile
{
    private const uint Magic = 0x48434345; // "ECCH"
    internal const ushort Version = 1;

    /// <param name="lost">Names of blocks that were unknown when the chunk was read, by index; used where the placeholder still stands.</param>
    public static void Write(Stream stream, ushort[]? blocks, BlockRegistry registry, IReadOnlyDictionary<int, string>? lost = null)
    {
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(Version);
        if (blocks is null || Array.TrueForAll(blocks, b => b == 0))
        {
            writer.Write((ushort)0);
            return;
        }

        // The index in the palette of every block.
        var cells = new ushort[blocks.Length];
        var paletteIndex = new Dictionary<ushort, ushort>();
        var lostIndex = new Dictionary<string, ushort>();
        var palette = new List<string>();
        ushort placeholder = registry.GetRoleBlock(BlockRoles.Placeholder);
        for (int i = 0; i < blocks.Length; i++)
        {
            ushort id = blocks[i], index;
            if (id == placeholder && id != 0 && lost != null && lost.TryGetValue(i, out string? name))
            {
                if (!lostIndex.TryGetValue(name, out index)) lostIndex[name] = index = Next(name);
            }
            else if (!paletteIndex.TryGetValue(id, out index))
                paletteIndex[id] = index = Next(registry.GetBlockName(id) ?? throw new InvalidDataException($"Unknown block ID {id}"));
            cells[i] = index;
        }
        writer.Write(checked((ushort)palette.Count));
        foreach (string name in palette) writer.Write(name);

        int start = 0;
        while (start < cells.Length)
        {
            int end = start + 1;
            while (end < cells.Length && cells[end] == cells[start]) end++;
            writer.Write(cells[start]);
            writer.Write((ushort)(end - start - 1)); // 4096 does not fit a ushort; store length - 1.
            start = end;
        }

        ushort Next(string name)
        {
            palette.Add(name);
            return checked((ushort)(palette.Count - 1));
        }
    }

    /// <summary>Returns the blocks, or null for an all-air chunk. Unknown blocks load as the placeholder, or as air when there is none.</summary>
    /// <param name="lost">The names of those blocks by index, for writing them again; null when there are none.</param>
    public static ushort[]? Read(Stream stream, BlockRegistry registry, out Dictionary<int, string>? lost)
    {
        lost = null;
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Magic) throw new InvalidDataException("Not a chunk file.");
        ushort version = reader.ReadUInt16();
        if (version != Version) throw new InvalidDataException($"Unsupported chunk file version {version}.");
        int paletteCount = reader.ReadUInt16();
        if (paletteCount == 0) return null;

        var ids = new ushort[paletteCount];
        var unknown = new string?[paletteCount];
        ushort placeholder = registry.GetRoleBlock(BlockRoles.Placeholder);
        for (int i = 0; i < paletteCount; i++)
        {
            string name = reader.ReadString();
            if (registry.TryGetBlockId(name, out ushort id)) ids[i] = id;
            else if (placeholder != 0) (ids[i], unknown[i]) = (placeholder, name);
        }

        var blocks = new ushort[ChunkData.BlockCount];
        int offset = 0;
        while (offset < blocks.Length)
        {
            ushort index = reader.ReadUInt16();
            int length = reader.ReadUInt16() + 1;
            if (index >= paletteCount || offset + length > blocks.Length) throw new InvalidDataException("Corrupt chunk run.");
            Array.Fill(blocks, ids[index], offset, length);
            if (unknown[index] is { } gone)
                for (int i = offset; i < offset + length; i++) (lost ??= [])[i] = gone;
            offset += length;
        }
        return blocks;
    }
}
