using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Block rows as bitmasks, so the meshers find the visible faces of 16 blocks with one bit operation. Every (x, y) row of
/// a chunk, padded by one cell on every side (18 x 18 rows), is a mask along z in which bit z + 1 stands for cell z.
/// A row's 16 blocks are contiguous in <see cref="ChunkData"/>, so one vector compare gives all its bits. A face toward
/// +Y is then <c>solid[x, y] &amp; air[x, y + 1]</c>, one toward +Z <c>solid &amp; (air &gt;&gt; 1)</c>, and so on.
/// </summary>
internal static class RowMasks
{
    /// <summary>Rows per axis, including the border.</summary>
    public const int Size = 18;
    public const int Length = Size * Size;
    /// <summary>The chunk's own cells, z 0..15.</summary>
    public const uint Interior = 0x1FFFE;
    /// <summary>All cells, z -1..16.</summary>
    public const uint Padded = 0x3FFFF;

    /// <summary>Unit offsets of the face directions: top, bottom, +Z, -Z, -X, +X.</summary>
    public static readonly (int X, int Y, int Z)[] Directions = [(0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1), (-1, 0, 0), (1, 0, 0)];

    // For neighbors that keep their blocks packed.
    [ThreadStatic] private static ushort[][]? _unpacked;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Index(int x, int y) => (x + 1) * Size + y + 1;

    /// <summary>
    /// The block arrays of the 3x3x3 neighbourhood at the chunk's own level, slot (dx + 1) * 9 + (dy + 1) * 3 + dz + 1;
    /// null where a chunk is missing or all air. Some belong to the thread, so they are only good until its next call.
    /// </summary>
    public static ushort[]?[] Neighborhood(ChunkProvider provider, ChunkCoord position, ushort[] center)
    {
        var result = new ushort[]?[27];
        for (int slot = 0; slot < 27; slot++)
        {
            if (slot == 13) { result[slot] = center; continue; }
            var coord = new ChunkCoord(position.X + slot / 9 - 1, position.Y + slot / 3 % 3 - 1, position.Z + slot % 3 - 1, position.LodLevel);
            result[slot] = provider.Chunkdata.TryGetValue(coord, out var neighbor) ? neighbor.ReadBlocks((_unpacked ??= new ushort[27][])[slot] ??= new ushort[ChunkData.BlockCount]) : null;
        }
        return result;
    }

    /// <summary>Fills <paramref name="air"/> with the air bits of the chunk and its one-cell border.</summary>
    public static void BuildAir(ushort[]?[] neighborhood, Span<uint> air)
    {
        for (int x = -1; x <= 16; x++)
        for (int y = -1; y <= 16; y++)
        {
            int slot = ((x >> 4) + 1) * 9 + ((y >> 4) + 1) * 3;
            int row = (x & 15) * 256 + (y & 15) * 16;
            var back = neighborhood[slot];
            var front = neighborhood[slot + 2];
            uint bits = RowAir(neighborhood[slot + 1], row) << 1;
            if (back == null || back[row + 15] == 0) bits |= 1u;
            if (front == null || front[row] == 0) bits |= 1u << 17;
            air[Index(x, y)] = bits;
        }
    }

    /// <summary>The same from one 18³ cube of cells, (x * 18 + y) * 18 + z from the border corner.</summary>
    public static void BuildAir(ReadOnlySpan<ushort> cells, Span<uint> air)
    {
        for (int row = 0; row < Length; row++)
        {
            uint bits = 0;
            for (int z = 0; z < Size; z++) if (cells[row * Size + z] == 0) bits |= 1u << z;
            air[row] = bits;
        }
    }

    private static uint RowAir(ushort[]? blocks, int row)
    {
        if (blocks == null) return 0xFFFF;
        var cells = blocks.AsSpan(row, 16);
        if (Vector256.IsHardwareAccelerated)
            return Vector256.Equals(Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(cells)), Vector256<ushort>.Zero).ExtractMostSignificantBits();
        uint bits = 0;
        for (int z = 0; z < 16; z++) if (cells[z] == 0) bits |= 1u << z;
        return bits;
    }

    /// <summary>The row next to (x, y) toward a direction, shifted so each bit lines up with the cell it borders.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Toward(ReadOnlySpan<uint> rows, int x, int y, (int X, int Y, int Z) direction)
    {
        uint bits = rows[Index(x + direction.X, y + direction.Y)];
        return direction.Z > 0 ? bits >> 1 : direction.Z < 0 ? bits << 1 : bits;
    }
}
