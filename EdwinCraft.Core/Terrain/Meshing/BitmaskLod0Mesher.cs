using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Experimental LOD0 mesher (see docs/lod-octree-plan.md, "Bitmasken-Meshing"): produces the same faces as
/// <see cref="Lod0Mesher"/>, but finds them with bitmasks instead of six neighbor lookups per block, and stores them
/// grouped by face direction (<see cref="DirectionStart"/>), so a renderer can skip directions that face away from the
/// camera. Not used by the game yet.
/// <para>
/// Each (x, y) row of the chunk, padded by one cell on every side (18 x 18 rows), becomes 18-bit masks along z: bit z+1
/// is set for air (<c>_air</c>), for AO occluders (<c>_occ</c>: non-air, not see-through) and for see-through blocks
/// (<c>_see</c>). Rows are contiguous in <see cref="ChunkData"/> (index x*256 + y*16 + z), so one 16-lane vector compare
/// gives a whole row's air bits. A face toward +Y is then <c>~air[x,y] &amp; air[x,y+1]</c>, toward +Z
/// <c>~air &amp; (air &gt;&gt; 1)</c>, and so on; set bits are walked with trailing-zero counts. AO reads the occluder
/// bits instead of the block arrays, so no lookup branches into neighbor chunks.
/// </para>
/// </summary>
public sealed class BitmaskLod0Mesher : BaseMesher
{
    private const int P = 18;
    private const uint Interior = 0x1FFFEu; // bits 1..16 = z 0..15
    private const uint Padded = 0x3FFFFu;

    // Per-thread scratch: meshing runs on worker threads, one mesh at a time per thread.
    [ThreadStatic] private static uint[]? t_air, t_occ, t_see;

    private ushort[] _blockData = [];
    private ushort[]?[] _neighborCache = new ushort[27][];
    private bool[] _seeThrough = [];
    private BlockLight? _light;
    private uint[] _air = [], _occ = [], _see = [];

    /// <summary>
    /// Face record index where each direction starts (top, bottom, +Z, -Z, -X, +X), plus the total count at index 6.
    /// Direction d holds records DirectionStart[d] .. DirectionStart[d + 1] - 1.
    /// </summary>
    public int[] DirectionStart { get; } = new int[7];

    public BitmaskLod0Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : base(provider, blockRegistry)
    {
        ChunkPosition = position;
        SourceChunkData = chunkData;
        SourceMeshRevision = chunkData.MeshRevision;
        model = Matrix4x4.CreateTranslation(new Vector3(position.X * 16, position.Y * 16, position.Z * 16));
        if (chunkData.Blocks is not { } blocks) return;
        _blockData = blocks;
        var registry = _blockRegistry;
        _seeThrough = registry.SeeThroughTable;
        for (int i = 0; i < 27; i++)
        {
            if (i == 13) { _neighborCache[i] = blocks; continue; }
            var coord = new ChunkCoord(position.X + i / 9 - 1, position.Y + i / 3 % 3 - 1, position.Z + i % 3 - 1, 0);
            _neighborCache[i] = _provider.Chunkdata.TryGetValue(coord, out var n) ? n.Blocks : null;
        }
        if (registry.LightEmitters.Length > 0)
        {
            bool[] seeThrough = _seeThrough;
            _light = BlockLight.Compute(_neighborCache, Lod0Mesher.EmitterIds(registry), registry.GetLightEmission,
                id => id == 0 || (id < seeThrough.Length && seeThrough[id]));
        }
        ushort[] seeIds = registry.SeeThroughIdArray;
        bool any = Lod0Mesher.ContainsSeeThrough(blocks, seeIds);
        foreach (int slot in FaceNeighborSlots)
            any = any || Lod0Mesher.ContainsSeeThrough(_neighborCache[slot], seeIds);
        _air = t_air ??= new uint[P * P];
        _occ = t_occ ??= new uint[P * P];
        _see = t_see ??= new uint[P * P];
        BuildMasks(any);
        BuildFaces(any);
        _neighborCache = [];
        _blockData = [];
        _seeThrough = [];
        _air = _occ = _see = [];
        _light?.Dispose();
        _light = null;
    }

    private static readonly int[] FaceNeighborSlots = [4, 22, 10, 16, 12, 14];

    private void BuildMasks(bool seeThroughMode)
    {
        for (int px = 0; px < P; px++)
        for (int py = 0; py < P; py++)
        {
            int x = px - 1, y = py - 1;
            int cx = (x >> 4) + 1, cy = (y >> 4) + 1; // 0, 1 or 2
            int lx = x & 15, ly = y & 15;
            int slot = cx * 9 + cy * 3;
            // Bits 1..16 from the row in the chunk at (cx, cy, z 0), bit 0 from z -1, bit 17 from z +1.
            var middle = _neighborCache[slot + 1];
            uint air = RowAir(middle, lx, ly) << 1;
            var back = _neighborCache[slot];
            var front = _neighborCache[slot + 2];
            if (back == null || back[lx * 256 + ly * 16 + 15] == 0) air |= 1u;
            if (front == null || front[lx * 256 + ly * 16] == 0) air |= 1u << 17;
            int p = px * P + py;
            _air[p] = air;
            if (!seeThroughMode)
            {
                _occ[p] = ~air & Padded;
                _see[p] = 0;
                continue;
            }
            uint see = 0;
            uint solid = ~air & Padded;
            while (solid != 0)
            {
                int bit = BitOperations.TrailingZeroCount(solid);
                solid &= solid - 1;
                ushort id = BlockAt(x, y, bit - 1);
                if (id < _seeThrough.Length && _seeThrough[id]) see |= 1u << bit;
            }
            _see[p] = see;
            _occ[p] = ~air & ~see & Padded;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint RowAir(ushort[]? blocks, int x, int y)
    {
        if (blocks == null) return 0xFFFFu;
        ref ushort start = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(blocks), x * 256 + y * 16);
        if (Vector256.IsHardwareAccelerated)
            return Vector256.Equals(Vector256.LoadUnsafe(ref start), Vector256<ushort>.Zero).ExtractMostSignificantBits();
        uint bits = 0;
        for (int z = 0; z < 16; z++) if (Unsafe.Add(ref start, z) == 0) bits |= 1u << z;
        return bits;
    }

    private void BuildFaces(bool seeThroughMode)
    {
        Faces.Clear();
        _faceCount = 0;
        for (int face = 0; face < 6; face++)
        {
            DirectionStart[face] = (int)_faceCount;
            var (dx, dy, dz) = FaceDirections[face];
            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
            {
                int p = (x + 1) * P + y + 1;
                uint self = ~_air[p] & Interior;
                if (self == 0) continue;
                int q = (x + 1 + dx) * P + y + 1 + dy;
                uint airN = _air[q], seeN = _see[q];
                if (dz > 0) { airN >>= 1; seeN >>= 1; }
                else if (dz < 0) { airN <<= 1; seeN <<= 1; }
                uint visible = self & airN;
                if (seeThroughMode)
                {
                    // Toward a see-through block, only when it is of another kind (no faces inside a glass pane).
                    uint check = self & seeN;
                    while (check != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(check);
                        check &= check - 1;
                        int z = bit - 1;
                        if (BlockAt(x + dx, y + dy, z + dz) != _blockData[x * 256 + y * 16 + z]) visible |= 1u << bit;
                    }
                }
                while (visible != 0)
                {
                    int bit = BitOperations.TrailingZeroCount(visible);
                    visible &= visible - 1;
                    CreateCubeFace(x, y, bit - 1, face);
                }
            }
        }
        DirectionStart[6] = (int)_faceCount;
    }

    private static readonly (int, int, int)[] FaceDirections = [(0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1), (-1, 0, 0), (1, 0, 0)];

    private void CreateCubeFace(int x, int y, int z, int face)
    {
        int id = _blockData[x * 256 + y * 16 + z];
        ushort layer = _blockRegistry.Get(id, face);
        int o = face * 36;
        byte ao0 = Ao(x, y, z, o), ao1 = Ao(x, y, z, o + 9), ao2 = Ao(x, y, z, o + 18), ao3 = Ao(x, y, z, o + 27);
        byte light = 0;
        if (_light != null)
        {
            var (dx, dy, dz) = FaceDirections[face];
            light = _light.At(x + dx, y + dy, z + dz);
        }
        AddFace(x, y, z, face, layer, ao0, ao1, ao2, ao3, light);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Occludes(int x, int y, int z) => ((_occ[(x + 1) * P + y + 1] >> (z + 1)) & 1u) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte Ao(int x, int y, int z, int o)
    {
        var a = AoOffsets;
        bool side1 = Occludes(x + a[o], y + a[o + 1], z + a[o + 2]);
        bool side2 = Occludes(x + a[o + 3], y + a[o + 4], z + a[o + 5]);
        if (side1 && side2) return 3;
        bool corner = Occludes(x + a[o + 6], y + a[o + 7], z + a[o + 8]);
        return (byte)((side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0));
    }

    private ushort BlockAt(int x, int y, int z)
    {
        if ((uint)(x | y | z) < 16u) return _blockData[x * 256 + y * 16 + z];
        var n = _neighborCache[((x >> 4) + 1) * 9 + ((y >> 4) + 1) * 3 + (z >> 4) + 1];
        return n != null ? n[(x & 15) * 256 + (y & 15) * 16 + (z & 15)] : (ushort)0;
    }

    // Same table as Lod0Mesher: per face and vertex, side 1, side 2 and corner offsets.
    private static readonly sbyte[] AoOffsets =
    [
        -1, 1, 0, 0, 1, 1, -1, 1, 1,   1, 1, 0, 0, 1, 1, 1, 1, 1,   1, 1, 0, 0, 1, -1, 1, 1, -1,   -1, 1, 0, 0, 1, -1, -1, 1, -1,
        -1, -1, 0, 0, -1, -1, -1, -1, -1,   1, -1, 0, 0, -1, -1, 1, -1, -1,   1, -1, 0, 0, -1, 1, 1, -1, 1,   -1, -1, 0, 0, -1, 1, -1, -1, 1,
        -1, 0, 1, 0, -1, 1, -1, -1, 1,   1, 0, 1, 0, -1, 1, 1, -1, 1,   1, 0, 1, 0, 1, 1, 1, 1, 1,   -1, 0, 1, 0, 1, 1, -1, 1, 1,
        1, 0, -1, 0, -1, -1, 1, -1, -1,   -1, 0, -1, 0, -1, -1, -1, -1, -1,   -1, 0, -1, 0, 1, -1, -1, 1, -1,   1, 0, -1, 0, 1, -1, 1, 1, -1,
        -1, 0, -1, -1, -1, 0, -1, -1, -1,   -1, 0, 1, -1, -1, 0, -1, -1, 1,   -1, 0, 1, -1, 1, 0, -1, 1, 1,   -1, 0, -1, -1, 1, 0, -1, 1, -1,
        1, 0, 1, 1, -1, 0, 1, -1, 1,   1, 0, -1, 1, -1, 0, 1, -1, -1,   1, 0, -1, 1, 1, 0, 1, 1, -1,   1, 0, 1, 1, 1, 0, 1, 1, 1,
    ];
}
