using System.Numerics;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// The outside of a chunk's blocks as sun rays see it: visible faces that lie side by side in a plane become one
/// rectangle, whatever their texture, so rays meet the same surface with a fraction of the triangles.
/// <para>
/// A ray towards the sun enters every hill through a face that looks away from the sun. The sun is above the horizon and
/// always somewhat towards +Z, so tops and +Z faces are never needed; <see cref="Faces"/> are the others.
/// </para>
/// <para>
/// A quad is one word: x, y, z of its lowest block (4 bits each), face (3), its length and its breadth in blocks - 1 (4 each),
/// and which part of a block it belongs to (3, see <c>BlockShapes.BoxCodes</c>). The length runs along z, for -Z faces along
/// y; the breadth along y for -X and +X faces, else along x.
/// </para>
/// </summary>
internal ref struct ShadowQuads
{
    /// <summary>Bottom, -Z, -X, +X.</summary>
    public static ReadOnlySpan<byte> Faces => [1, 3, 4, 5];
    /// <summary>Numbers <see cref="ShadowQuads(Span{ushort})"/> needs.</summary>
    public const int Length = 4 * 16 * 16;

    // Per face and plane 16 rows (the breadth) of 16 bits (the length).
    private readonly Span<ushort> _rows;

    /// <param name="rows">Working memory, all zero.</param>
    public ShadowQuads(Span<ushort> rows) => _rows = rows;

    /// <summary>Adds the faces of the row (x, y) whose bit z is set. Tops and +Z faces are left out.</summary>
    public readonly void Add(int face, int x, int y, uint cells)
    {
        switch (face)
        {
            case 1: _rows[y * 16 + x] = (ushort)cells; break;
            case 3:
                for (; cells != 0; cells &= cells - 1) _rows[256 + BitOperations.TrailingZeroCount(cells) * 16 + x] |= (ushort)(1 << y);
                break;
            case 4 or 5: _rows[(face - 2) * 256 + x * 16 + y] = (ushort)cells; break;
        }
    }

    /// <summary>A face of a part of a block, which stays on its own.</summary>
    public static uint Part(int face, int x, int y, int z, int box) => Pack(face, x, y, z) | (uint)box << 23;

    /// <summary>
    /// Appends the rectangles. They end at multiples of <paramref name="size"/> blocks: 16, or 8 when octants of the chunk can be hidden one by one.
    /// </summary>
    public readonly void Build(List<uint> quads, int size)
    {
        for (int f = 0; f < Faces.Length; f++)
        for (int plane = 0; plane < 16; plane++)
        {
            var rows = _rows.Slice(f * 256 + plane * 16, 16);
            for (int row = 0; row < 16; row++)
                while (rows[row] != 0)
                {
                    uint left = rows[row];
                    int start = BitOperations.TrailingZeroCount(left);
                    int length = Math.Min(BitOperations.TrailingZeroCount(~(left >> start)), size - start % size), breadth = 1;
                    uint mask = (1u << length) - 1 << start;
                    while ((row + breadth) % size != 0 && (rows[row + breadth] & mask) == mask) breadth++;
                    for (int i = 0; i < breadth; i++) rows[row + i] &= (ushort)~mask;
                    int face = Faces[f];
                    uint place = face switch { 1 => Pack(face, row, plane, start), 3 => Pack(face, row, start, plane), _ => Pack(face, plane, row, start) };
                    quads.Add(place | (uint)(length - 1) << 15 | (uint)(breadth - 1) << 19);
                }
        }
    }

    private static uint Pack(int face, int x, int y, int z) => (uint)x | (uint)y << 4 | (uint)z << 8 | (uint)face << 12;
}
