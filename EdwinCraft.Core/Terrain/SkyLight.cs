using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// How much light of the sky gets to each cell of a cube, the same rule for cells of any size: what has nothing but air
/// above it is fully lit; a roof darkens what is below, the less the higher it is, because light comes in from the sides,
/// and not at all from <see cref="Range"/> blocks on. From there light spreads through open cells and loses a fifteenth
/// per block. So it depends on the terrain alone, never on where the cube lies. One thread at a time.
/// </summary>
public sealed class SkyLight
{
    /// <summary>Cells per axis of the cube.</summary>
    public const int Size = 128;
    /// <summary>Blocks above a place in which a roof counts.</summary>
    public const int Range = 256;
    /// <summary>The level of full light, and what a block of way takes.</summary>
    public const int Full = 60, LossPerBlock = 4;

    private readonly int _cellSize, _loss;
    private readonly byte[] _byHeight = new byte[Range + 1];
    // Per column of the cube how many blocks are open above the cell that comes next.
    private readonly int[] _above = new int[Size * Size];
    private readonly List<int>[] _waiting = [.. Enumerable.Range(0, Full + 1).Select(_ => new List<int>())];

    /// <summary>Light by cell, x first, then y, then z; 0 where a cell is solid.</summary>
    public byte[] Levels { get; } = new byte[Size * Size * Size];
    /// <summary>1 for cells light passes. The outermost layer has none, which saves asking whether a neighbour is still inside.</summary>
    public byte[] Open { get; } = new byte[Size * Size * Size];

    /// <param name="cellSize">Blocks per cell and axis.</param>
    public SkyLight(int cellSize)
    {
        _cellSize = cellSize;
        _loss = LossPerBlock * cellSize;
        for (int i = 0; i <= Range; i++)
        {
            float height = (float)i / Range;
            _byHeight[i] = (byte)MathF.Round(Full * height * height * (3 - 2 * height));
        }
    }

    public static int Index(int x, int y, int z) => (z * Size + y) * Size + x;

    /// <summary>Starts over, <see cref="Range"/> blocks above the cube, with the open sky above that.</summary>
    public void Clear()
    {
        Array.Clear(Levels);
        Array.Clear(Open);
        Array.Fill(_above, Range);
    }

    /// <summary>The next cell down a column. Every column is told from the top down, beginning above the cube.</summary>
    /// <param name="y">From <see cref="Size"/> on it lies above the cube and only shades what is below.</param>
    public void Add(int x, int y, int z, bool open)
    {
        ref int above = ref _above[z * Size + x];
        if (!open)
        {
            above = 0;
            return;
        }
        if (y is > 0 and < Size - 1 && x is > 0 and < Size - 1 && z is > 0 and < Size - 1)
        {
            int cell = Index(x, y, z);
            Open[cell] = 1;
            Levels[cell] = _byHeight[above];
        }
        above = Math.Min(above + _cellSize, Range);
    }

    /// <summary>Lets the light spread once all cells are told.</summary>
    public void Spread()
    {
        if (_loss >= Full) return;
        for (int i = Size * Size; i < Levels.Length - Size * Size; i++)
        {
            int next = Levels[i] - _loss;
            if (next > 0 && (Takes(i - 1, next) || Takes(i + 1, next) || Takes(i - Size, next) || Takes(i + Size, next) || Takes(i - Size * Size, next) || Takes(i + Size * Size, next)))
                _waiting[next + _loss].Add(i);
        }
        // From bright to dark, so nearly every cell gets its final level the first time it is reached.
        for (int level = Full; level > _loss; level--)
        {
            int next = level - _loss;
            foreach (int cell in _waiting[level])
            {
                if (Levels[cell] > level) continue; // Reached again by something brighter.
                Visit(cell - 1); Visit(cell + 1);
                Visit(cell - Size); Visit(cell + Size);
                Visit(cell - Size * Size); Visit(cell + Size * Size);
            }
            _waiting[level].Clear();

            void Visit(int cell)
            {
                if (!Takes(cell, next)) return;
                Levels[cell] = (byte)next;
                if (next > _loss) _waiting[next].Add(cell);
            }
        }
    }

    private bool Takes(int cell, int level) => Levels[cell] < level && Open[cell] != 0;

    /// <summary>
    /// Gives solid cells the average light of the open ones around them. A surface within a large cell then has the light
    /// in front of it, whether more or less than half of the cell is solid.
    /// </summary>
    public void LightSurfaces()
    {
        for (int z = 1; z < Size - 1; z++)
        for (int y = 1; y < Size - 1; y++)
        for (int x = 1; x < Size - 1; x++)
        {
            int cell = Index(x, y, z);
            if (Open[cell] != 0) continue;
            int sum = 0, count = 0;
            for (int dz = -Size * Size; dz <= Size * Size; dz += Size * Size)
            for (int dy = -Size; dy <= Size; dy += Size)
            for (int near = cell + dz + dy - 1, last = near + 2; near <= last; near++)
            {
                // Solid cells are left out, also those that have got their light already.
                sum += Levels[near] * Open[near];
                count += Open[near];
            }
            if (count > 0) Levels[cell] = (byte)(sum / count);
        }
    }
}
