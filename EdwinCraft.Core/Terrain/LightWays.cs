using System.Numerics;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// Where the light of a carried lantern gets to: a flood fill through the open cells around it. A cell the light reaches on
/// a shortest way is fully lit, one behind a corner less the longer the way around is, one behind a wall not at all. How
/// bright a lit place is, is not in here: that depends on its exact distance, which changes with every step of the carrier.
/// </summary>
public sealed class LightWays
{
    /// <summary>Cells per axis of the cube around the lantern.</summary>
    public const int Size = 32;
    /// <summary>Extra steps after which nothing is left of the light. Going around something always takes an even number more.</summary>
    private const int Detour = 6;
    private const int Middle = Size / 2;
    private const int Unknown = 0, Closed = -1;

    // Steps from the lantern plus one, or one of the two above.
    private readonly short[] _steps = new short[Size * Size * Size];
    private readonly int[] _queue = new int[Size * Size * Size];

    /// <summary>
    /// Two bytes per cell, x first, then y, then z: the light that gets there, and 255 for cells it reached. The others
    /// are 0 in both, so that a blend of neighbouring cells divided by its second value leaves walls out.
    /// </summary>
    public byte[] Cells { get; } = new byte[Size * Size * Size * 2];

    /// <summary>The lowest corner of the cube, in blocks.</summary>
    public (int X, int Y, int Z) Origin { get; private set; }

    /// <param name="open">Whether light passes through the cell at a world position.</param>
    public void Compute(Vector3 lantern, Func<int, int, int, bool> open)
    {
        var (ox, oy, oz) = Origin = OriginOf(lantern);
        Array.Clear(_steps);
        Array.Clear(Cells);
        int head = 0, tail = 0;
        int start = Index(Middle, Middle, Middle);
        _steps[start] = 1;
        _queue[tail++] = start;
        while (head < tail)
        {
            int cell = _queue[head++];
            int x = cell % Size, y = cell / Size % Size, z = cell / (Size * Size);
            int steps = _steps[cell] - 1;
            int around = steps - Math.Abs(x - Middle) - Math.Abs(y - Middle) - Math.Abs(z - Middle);
            Cells[cell * 2] = (byte)(255 * Math.Max(Detour - around, 0) / Detour);
            Cells[cell * 2 + 1] = 255;
            Visit(x + 1, y, z); Visit(x - 1, y, z);
            Visit(x, y + 1, z); Visit(x, y - 1, z);
            Visit(x, y, z + 1); Visit(x, y, z - 1);

            void Visit(int nx, int ny, int nz)
            {
                if ((uint)nx >= Size || (uint)ny >= Size || (uint)nz >= Size) return;
                int n = Index(nx, ny, nz);
                if (_steps[n] != Unknown) return;
                // The corners of the cube are out of the light's reach.
                int dx = nx - Middle, dy = ny - Middle, dz = nz - Middle;
                if (dx * dx + dy * dy + dz * dz > Middle * Middle) return;
                if (!open(ox + nx, oy + ny, oz + nz)) { _steps[n] = Closed; return; }
                _steps[n] = (short)(steps + 2);
                _queue[tail++] = n;
            }
        }
    }

    /// <summary>How much of the light gets to the cell at a world position, in [0, 1].</summary>
    public float At(Vector3 place)
    {
        int x = (int)MathF.Floor(place.X) - Origin.X, y = (int)MathF.Floor(place.Y) - Origin.Y, z = (int)MathF.Floor(place.Z) - Origin.Z;
        return (uint)x < Size && (uint)y < Size && (uint)z < Size ? Cells[Index(x, y, z) * 2] / 255f : 0;
    }

    /// <summary>Origin the cube around a lantern at this place has.</summary>
    public static (int X, int Y, int Z) OriginOf(Vector3 lantern) =>
        ((int)MathF.Floor(lantern.X) - Middle, (int)MathF.Floor(lantern.Y) - Middle, (int)MathF.Floor(lantern.Z) - Middle);

    private static int Index(int x, int y, int z) => (z * Size + y) * Size + x;
}
