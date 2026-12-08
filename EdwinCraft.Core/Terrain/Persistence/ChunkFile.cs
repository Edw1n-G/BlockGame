using System.Text;
using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// Chunk file format, little-endian: magic "ECCH", format version, palette of block names,
/// then run-length pairs (palette index, run length) covering all 4096 blocks in storage order.
/// An empty palette marks an all-air chunk.
/// </summary>
internal static class ChunkFile
{
    private const uint Magic = 0x48434345; // "ECCH"
    internal const ushort Version = 1;

    public static void Write(Stream stream, ushort[]? blocks, BlockRegistry registry)
    {
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(Version);
        if (blocks is null || Array.TrueForAll(blocks, b => b == 0))
        {
            writer.Write((ushort)0);
            return;
        }

        var paletteIndex = new Dictionary<ushort, ushort>();
        var palette = new List<string>();
        foreach (ushort id in blocks)
        {
            if (paletteIndex.ContainsKey(id)) continue;
            paletteIndex[id] = checked((ushort)palette.Count);
            palette.Add(registry.GetBlockName(id) ?? throw new InvalidDataException($"Unknown block ID {id}"));
        }
        writer.Write(checked((ushort)palette.Count));
        foreach (string name in palette) writer.Write(name);

        int start = 0;
        while (start < blocks.Length)
        {
            int end = start + 1;
            while (end < blocks.Length && blocks[end] == blocks[start]) end++;
            writer.Write(paletteIndex[blocks[start]]);
            writer.Write((ushort)(end - start - 1)); // 4096 does not fit a ushort; store length - 1.
            start = end;
        }
    }

    /// <summary>Returns the blocks, or null for an all-air chunk. Unknown block names load as air.</summary>
    public static ushort[]? Read(Stream stream, BlockRegistry registry)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Magic) throw new InvalidDataException("Not a chunk file.");
        ushort version = reader.ReadUInt16();
        if (version != Version) throw new InvalidDataException($"Unsupported chunk file version {version}.");
        int paletteCount = reader.ReadUInt16();
        if (paletteCount == 0) return null;

        var ids = new ushort[paletteCount];
        for (int i = 0; i < paletteCount; i++)
            ids[i] = registry.TryGetBlockId(reader.ReadString(), out ushort id) ? id : (ushort)0;

        var blocks = new ushort[ChunkData.BlockCount];
        int offset = 0;
        while (offset < blocks.Length)
        {
            ushort index = reader.ReadUInt16();
            int length = reader.ReadUInt16() + 1;
            if (index >= paletteCount || offset + length > blocks.Length) throw new InvalidDataException("Corrupt chunk run.");
            Array.Fill(blocks, ids[index], offset, length);
            offset += length;
        }
        return blocks;
    }
}
