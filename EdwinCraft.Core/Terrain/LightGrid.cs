using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// How much light gets to each block of a cube of chunks around the player: from the sky (<see cref="SkyLight"/>), which
/// makes caves dark, and from placed lanterns, whose light loses one level per block on its way through open cells.
/// </summary>
/// <param name="far">Knows how much light comes in from the sides, for which this cube is too small; made of LOD1 chunks. Null for none.</param>
public sealed class LightGrid(FarSkyLight? far = null) : ILightCube
{
    private const int Size = SkyLight.Size, MaxLamp = BlockRegistry.MaxLight;

    /// <summary>
    /// A cell per block, x first, then y, then z, as the texture format R5G6B5 has them: twice the light of lanterns, light
    /// of the sky, and 31 for an open cell. Cells light does not pass are 0, so that a blend of neighbouring cells divided
    /// by the last value leaves walls out.
    /// </summary>
    public ushort[] Cells { get; } = new ushort[Size * Size * Size];

    public byte Level => 0;
    public int Chunks => Size / ChunkData.ChunkSize;
    public ChunkCoord Corner { get; private set; }

    private readonly SkyLight _sky = new(1);
    private readonly byte[] _lamps = new byte[Size * Size * Size];
    // Cells to spread lantern light from, by level.
    private readonly List<int>[] _waiting = [.. Enumerable.Range(0, MaxLamp + 1).Select(_ => new List<int>())];
    // For the blocks of chunks that keep them packed.
    private readonly ushort[] _blocks = new ushort[ChunkData.BlockCount];

    /// <inheritdoc/>
    /// <remarks>Chunks that are not loaded, such as those the player cannot see, count as the far chunks around them have them.</remarks>
    public void Compute(ChunkCoord corner, Func<ChunkCoord, ChunkData?> chunk, BlockRegistry blocks)
    {
        const int size = ChunkData.ChunkSize;
        Corner = corner;
        _sky.Clear();
        Array.Clear(_lamps);
        bool[] passes = blocks.PassesLight;
        byte[] emission = [.. Enumerable.Range(0, blocks.BlockCount).Select(id => Math.Min(blocks.GetLightEmission((ushort)id), (byte)MaxLamp))];

        for (int cz = 0; cz < Chunks; cz++)
        for (int cx = 0; cx < Chunks; cx++)
        for (int cy = Chunks - 1 + SkyLight.Range / size; cy >= 0; cy--)
        {
            var coord = new ChunkCoord(corner.X + cx, corner.Y + cy, corner.Z + cz, 0);
            if (chunk(coord) is { } data) Add(data.ReadBlocks(_blocks), cx * size, cy * size, cz * size, passes, emission);
            else Add(SolidParts.Find(coord, chunk) ?? default, cx * size, cy * size, cz * size);
        }
        SpreadLamps();
        if (far is not null)
        {
            int scale = LodTree.Size(far.Level) / SolidParts.Count, count = Size / scale + 2;
            var sides = new byte[count * count * count];
            if (far.CopyAround(corner, count, sides)) _sky.LightSides(sides, scale);
        }
        _sky.Spread();
        for (int i = 0; i < Cells.Length; i++)
            Cells[i] = _sky.Open[i] == 0 ? (ushort)0 : (ushort)(_lamps[i] << 12 | _sky.Levels[i] << 5 | 31);
    }

    private void Add(ushort[]? blocks, int cornerX, int cornerY, int cornerZ, bool[] passes, byte[] emission)
    {
        for (int z = 0; z < ChunkData.ChunkSize; z++)
        for (int x = 0; x < ChunkData.ChunkSize; x++)
        for (int y = ChunkData.ChunkSize - 1; y >= 0; y--)
        {
            ushort block = blocks?[ChunkData.ToIndex(x, y, z)] ?? 0;
            var (wx, wy, wz) = (cornerX + x, cornerY + y, cornerZ + z);
            _sky.Add(wx, wy, wz, passes[block]);
            if (emission[block] > 0 && wy is > 0 and < Size - 1 && wx is > 0 and < Size - 1 && wz is > 0 and < Size - 1)
                _waiting[emission[block]].Add(SkyLight.Index(wx, wy, wz));
        }
    }

    private void Add(SolidParts solid, int cornerX, int cornerY, int cornerZ)
    {
        for (int z = 0; z < ChunkData.ChunkSize; z++)
        for (int x = 0; x < ChunkData.ChunkSize; x++)
        for (int y = ChunkData.ChunkSize - 1; y >= 0; y--)
            _sky.Add(cornerX + x, cornerY + y, cornerZ + z, !solid[x >> 2, y >> 2, z >> 2]);
    }

    // From bright to dark, so nearly every cell gets its final level the first time it is reached.
    private void SpreadLamps()
    {
        for (int level = MaxLamp; level > 1; level--)
        {
            foreach (int cell in _waiting[level])
            {
                if (_lamps[cell] > level) continue; // Reached again by something brighter.
                Visit(cell - 1); Visit(cell + 1);
                Visit(cell - Size); Visit(cell + Size);
                Visit(cell - Size * Size); Visit(cell + Size * Size);
            }

            void Visit(int cell)
            {
                if (_sky.Open[cell] == 0 || _lamps[cell] >= level - 1) return;
                _lamps[cell] = (byte)(level - 1);
                _waiting[level - 1].Add(cell);
            }
        }
        foreach (var cells in _waiting) cells.Clear();
    }

    /// <summary>
    /// Light of the sky (up to <see cref="SkyLight.Full"/>) and of lanterns (up to <see cref="BlockRegistry.MaxLight"/>) at a
    /// cell of the cube, counted from its corner; both 0 where light does not pass.
    /// </summary>
    public (int Sky, int Lamp) At(int x, int y, int z) => (_sky.Levels[SkyLight.Index(x, y, z)], _lamps[SkyLight.Index(x, y, z)]);
}
