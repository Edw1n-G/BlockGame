using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Blocks.Models;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Meshes full-resolution chunks with per-vertex ambient occlusion. Visible faces and AO come from bitmasks
/// (<see cref="RowMasks"/>); records are grouped by direction (<see cref="FaceGroups"/>).
/// </summary>
public class Lod0Mesher : BaseMesher
{
    // Block arrays read through ChunkData.Blocks are never mutated afterwards (edits copy first),
    // so whether one holds a see-through block can be cached per array.
    private static readonly ConditionalWeakTable<ushort[], SeeThroughScan> SeeThroughScans = new();
    private sealed record SeeThroughScan(ushort[] Ids, bool Contains);

    private static bool ContainsSeeThrough(ushort[]? blocks, ushort[] ids)
    {
        if (blocks == null || ids.Length == 0) return false;
        if (SeeThroughScans.TryGetValue(blocks, out var scan) && ReferenceEquals(scan.Ids, ids)) return scan.Contains;
        bool contains = ids.Length == 1 ? blocks.AsSpan().Contains(ids[0]) : blocks.AsSpan().IndexOfAny(ids) >= 0;
        SeeThroughScans.AddOrUpdate(blocks, new SeeThroughScan(ids, contains));
        return contains;
    }

    // One shared emitter array per registry, so BlockLight's per-array scan cache stays valid across meshes.
    private static readonly ConditionalWeakTable<BlockRegistry, ushort[]> EmitterArrays = new();
    private static ushort[] EmitterIds(BlockRegistry registry) =>
        EmitterArrays.GetValue(registry, r => r.LightEmitters.ToArray());

    public Lod0Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : this(position, chunkData, provider, blockRegistry, null) { }

    internal Lod0Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
        BlockRegistry? blockRegistry, Action? snapshotsCaptured)
    : base(provider, blockRegistry)
    {
        ChunkPosition = position;
        SourceChunkData = chunkData;
        // Capture before borrowing blocks: an edit during capture conservatively rejects this build.
        SourceMeshRevision = chunkData.MeshRevision;
        model = Matrix4x4.CreateTranslation(new Vector3(position.X * 16, position.Y * 16, position.Z * 16));
        if (chunkData.Blocks is not { } blocks) return;
        var neighborhood = RowMasks.Neighborhood(_provider, position, blocks);
        snapshotsCaptured?.Invoke();
        Build(blocks, neighborhood);
    }

    private void Build(ushort[] blocks, ushort[]?[] neighborhood)
    {
        Span<uint> air = stackalloc uint[RowMasks.Length];
        RowMasks.BuildAir(neighborhood, air);

        // See-through blocks (water, glass): faces of other blocks next to them are kept, faces between two blocks of the
        // same kind are not, and they do not darken ambient occlusion. They matter only in this chunk and its face
        // neighbors, so most chunks need no second mask.
        var registry = _blockRegistry;
        bool[] seeThrough = registry.SeeThroughTable;
        bool any = false;
        foreach (int slot in FaceNeighborhoodSlots)
            any = any || ContainsSeeThrough(neighborhood[slot], registry.SeeThroughIdArray);
        // Slabs and stairs are see-through blocks drawn as their boxes.
        var shapes = registry.ShapeTable;
        bool[] layered = registry.LayeredTable;
        bool anyShaped = false;
        // Cells of this chunk whose block is a model: its quads come after all block faces.
        var models = registry.Models;
        List<int>? modelled = null;
        Span<uint> see = any ? stackalloc uint[RowMasks.Length] : default, shaped = any ? stackalloc uint[RowMasks.Length] : default, modelRows = any ? stackalloc uint[RowMasks.Length] : default;
        Span<uint> occluders = stackalloc uint[RowMasks.Length];
        for (int row = 0; row < RowMasks.Length; row++) occluders[row] = ~air[row] & RowMasks.Padded;
        if (any)
        {
            see.Clear();
            shaped.Clear();
            modelRows.Clear();
            for (int x = -1; x <= 16; x++)
            for (int y = -1; y <= 16; y++)
            {
                int row = RowMasks.Index(x, y);
                for (uint rest = occluders[row]; rest != 0; rest &= rest - 1)
                {
                    int bit = BitOperations.TrailingZeroCount(rest);
                    ushort id = BlockAt(neighborhood, x, y, bit - 1);
                    if (!seeThrough[id]) continue;
                    see[row] |= 1u << bit;
                    if (models.Has(id))
                    {
                        // No faces of its own, like a part, but nothing AddParts could draw.
                        modelRows[row] |= 1u << bit;
                        if ((uint)x < 16 && (uint)y < 16 && bit is >= 1 and <= 16) (modelled ??= []).Add(x * 256 + y * 16 + bit - 1);
                        continue;
                    }
                    if (shapes[id] == BlockShape.Whole) continue;
                    shaped[row] |= 1u << bit;
                    anyShaped = true;
                }
                occluders[row] &= ~see[row];
            }
        }

        // Lantern light around this chunk; null when no emitter is within the 3x3x3 neighbourhood.
        using BlockLight? light = registry.LightEmitters.Length == 0 ? null
            : BlockLight.Compute(neighborhood, EmitterIds(registry), registry.GetLightEmission,
                id => id == 0 || (id < seeThrough.Length && seeThrough[id]));

        var shadows = new ShadowQuads(stackalloc ushort[ShadowQuads.Length]);
        bool[] letsLightThrough = registry.LetsLightThrough;
        List<uint>? parted = null;
        Span<int> starts = stackalloc int[FaceGroups.Count + 1];
        for (int group = 0; group < FaceGroups.Count; group++)
        {
            starts[group] = (int)_faceCount;
            int face = FaceGroups.StorageOrder[group];
            var direction = RowMasks.Directions[face];
            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
            {
                uint self = ~air[RowMasks.Index(x, y)] & RowMasks.Interior;
                if (self == 0) continue;
                uint visible = self & RowMasks.Toward(air, x, y, direction);
                int blockRow = x * 256 + y * 16;
                if (any)
                {
                    // Toward a see-through block only when it is of another kind (no faces inside a glass pane) or stalks.
                    for (uint rest = self & RowMasks.Toward(see, x, y, direction); rest != 0; rest &= rest - 1)
                    {
                        int z = BitOperations.TrailingZeroCount(rest) - 1;
                        ushort own = blocks[blockRow + z];
                        if (layered[own] || BlockAt(neighborhood, x + direction.X, y + direction.Y, z + direction.Z) != own)
                            visible |= 1u << (z + 1);
                    }
                }
                if (any)
                    // Doors are drawn as leaves, not as cubes.
                    for (uint rest = visible & see[RowMasks.Index(x, y)]; rest != 0; rest &= rest - 1)
                    {
                        int bit = BitOperations.TrailingZeroCount(rest);
                        if (registry.IsDoor(blocks[blockRow + bit - 1])) visible &= ~(1u << bit);
                    }
                uint parts = anyShaped ? shaped[RowMasks.Index(x, y)] & RowMasks.Interior : 0;
                visible &= ~parts;
                if (modelled != null) visible &= ~modelRows[RowMasks.Index(x, y)];
                if (visible != 0)
                {
                    int first = (int)_faceCount;
                    AddRow(blocks, occluders, light, x, y, face, visible);
                    if (any && face == BlockRegistry.Top && (visible & modelRows[RowMasks.Index(x, y + 1)]) != 0) AddGround(neighborhood, x, y, visible, first);
                    uint casting = visible >> 1;
                    if (any)
                        for (uint rest = visible & see[RowMasks.Index(x, y)]; rest != 0; rest &= rest - 1)
                        {
                            int z = BitOperations.TrailingZeroCount(rest) - 1;
                            if (letsLightThrough[blocks[blockRow + z]]) casting &= ~(1u << z);
                        }
                    shadows.Add(face, x, y, casting);
                }
                for (; parts != 0; parts &= parts - 1)
                    AddParts(blocks[blockRow + BitOperations.TrailingZeroCount(parts) - 1], neighborhood, shapes, occluders, light,
                        x, y, BitOperations.TrailingZeroCount(parts) - 1, face, parted ??= []);
            }
        }
        starts[FaceGroups.Count] = (int)_faceCount;
        Groups = new FaceGroups(starts);
        if (modelled != null) AddModels(blocks, modelled, light);
        AddShadowQuads(shadows, CollectionsMarshal.AsSpan(parted), size: 16);
    }

    /// <summary>Notes on the top faces just added for a row, from <paramref name="first"/> on, which plants stand on them (see <see cref="BlockModels.GroundOf"/>).</summary>
    private void AddGround(ushort[]?[] neighborhood, int x, int y, uint visible, int first)
    {
        var words = CollectionsMarshal.AsSpan(Faces);
        for (int i = first; visible != 0; visible &= visible - 1, i++)
            words[i * 2 + 1] |= _blockRegistry.Models.GroundOf(BlockAt(neighborhood, x, y + 1, BitOperations.TrailingZeroCount(visible) - 1));
    }

    /// <summary>Adds the quads of the blocks in these cells that are models.</summary>
    private void AddModels(ushort[] blocks, List<int> cells, BlockLight? light)
    {
        var models = _blockRegistry.Models;
        var faces = models.Faces;
        ModelBlocks = new uint[cells.Count];
        for (int i = 0; i < cells.Count; i++)
        {
            int x = cells[i] >> 8, y = cells[i] >> 4 & 15, z = cells[i] & 15;
            ushort block = blocks[cells[i]];
            ModelBlocks[i] = BlockModels.PackPlaced(x, y, z, models.Of(block)!.TurnAt(ChunkPosition.X * 16 + x, ChunkPosition.Y * 16 + y, ChunkPosition.Z * 16 + z), block);
        }
        // First the details of all blocks, so that the graphics card can leave them out far away.
        foreach (bool details in new[] { true, false })
            foreach (int cell in cells)
            {
                int x = cell >> 8, y = cell >> 4 & 15, z = cell & 15;
                var entry = models.Of(blocks[cell])!;
                int first = entry.FirstAt(ChunkPosition.X * 16 + x, ChunkPosition.Y * 16 + y, ChunkPosition.Z * 16 + z), count = entry.Model.DetailCount;
                if (!details) (first, count) = (first + count, entry.Count - count);
                var words = AppendFaces(count);
                faces.Slice(first * 2, count * 2).CopyTo(words);
                uint place = (uint)x | (uint)y << 4 | (uint)z << 8, glow = light == null ? 0u : (light.At(x, y, z) & 15u) << 8;
                for (int i = 0; i < words.Length; i += 2)
                {
                    words[i] |= place;
                    words[i + 1] |= glow;
                }
                ModelCount += count;
                if (details) ModelDetailCount += count;
            }
    }

    /// <summary>Adds the faces in one direction of the boxes a slab, stairs or a small block consist of.</summary>
    private void AddParts(ushort block, ushort[]?[] neighborhood, BlockShape[] shapes, ReadOnlySpan<uint> occluders, BlockLight? light, int x, int y, int z, int face, List<uint> shadowQuads)
    {
        var (dx, dy, dz) = RowMasks.Directions[face];
        bool casts = ShadowQuads.Faces.Contains((byte)face);
        foreach (byte box in BlockShapes.BoxCodes(shapes[block]))
        {
            // The first box of stairs is under the step, and the floor under a small box.
            if (box > (byte)BlockShape.UpperHalf && face == BlockRegistry.Bottom) continue;
            int side = BlockShapes.BoxSide(box, face);
            // A side in the middle of the cell looks into the cell itself, which no neighbour hides or darkens from the front.
            int ox = x, oy = y, oz = z;
            if (side != 0)
            {
                ox += dx; oy += dy; oz += dz;
                if (((occluders[RowMasks.Index(ox, oy)] >> (oz + 1)) & 1) != 0) continue;
                ushort nextBlock = BlockAt(neighborhood, ox, oy, oz);
                var next = shapes[nextBlock];
                // Opposite faces are 0 and 1, 2 and 3, 4 and 5.
                // Stalks and models hide nothing.
                if (next != BlockShape.Whole && !_blockRegistry.Models.Has(nextBlock) && !_blockRegistry.LayeredTable[nextBlock] && (side & ~BlockShapes.ShapeSide(next, face ^ 1)) == 0) continue;
            }
            uint around = 0;
            for (int u = 0; u < 3; u++)
            for (int v = 0; v < 3; v++)
            {
                // The axes of AoTables.
                int cx = ox + (dx != 0 ? 0 : u - 1), cy = oy + (dy != 0 ? 0 : dx != 0 ? u - 1 : v - 1), cz = oz + (dz != 0 ? 0 : v - 1);
                around |= ((occluders[RowMasks.Index(cx, cy)] >> (cz + 1)) & 1) << (u * 3 + v);
            }
            uint blockLight = light == null ? 0u : light.At(ox, oy, oz);
            var words = AppendFaces(1);
            words[0] = (uint)x | ((uint)y << 4) | ((uint)z << 8) | ((uint)face << 12) | ((uint)_blockRegistry.Get(block, face) << 15);
            words[1] = AoTables[face * 512 + (int)around] | ((blockLight & 15) << 8) | ((uint)box << 12);
            if (casts) shadowQuads.Add(ShadowQuads.Part(face, x, y, z, box));
        }
    }

    /// <summary>Adds one face per set bit of <paramref name="visible"/> (bit z + 1) in the row (x, y).</summary>
    private void AddRow(ushort[] blocks, ReadOnlySpan<uint> occluders, BlockLight? light, int x, int y, int face, uint visible)
    {
        var (dx, dy, dz) = RowMasks.Directions[face];
        var aoTable = AoTables.AsSpan(face * 512, 512);
        // The 3x3 cells the face looks at, as nine bits (see AoTables). For the Y and X directions three rows hold them,
        // three bits each; for Z every row holds one.
        uint r0 = 0, r1 = 0, r2 = 0;
        if (dy != 0)
        {
            int row = RowMasks.Index(x, y + dy);
            r0 = occluders[row - RowMasks.Size]; r1 = occluders[row]; r2 = occluders[row + RowMasks.Size];
        }
        else if (dx != 0)
        {
            int row = RowMasks.Index(x + dx, y);
            r0 = occluders[row - 1]; r1 = occluders[row]; r2 = occluders[row + 1];
        }

        int blockRow = x * 256 + y * 16;
        var words = AppendFaces(BitOperations.PopCount(visible));
        uint position = (uint)x | ((uint)y << 4) | ((uint)face << 12);
        for (int i = 0; visible != 0; visible &= visible - 1, i += 2)
        {
            int z = BitOperations.TrailingZeroCount(visible) - 1;
            uint around;
            if (dz == 0) around = ((r0 >> z) & 7) | (((r1 >> z) & 7) << 3) | (((r2 >> z) & 7) << 6);
            else
            {
                around = 0;
                int bit = z + 1 + dz, center = RowMasks.Index(x, y);
                for (int u = 0; u < 3; u++)
                for (int v = 0; v < 3; v++)
                    around |= ((occluders[center + (u - 1) * RowMasks.Size + v - 1] >> bit) & 1) << (u * 3 + v);
            }
            // The light of the open cell the face looks into.
            uint blockLight = light == null ? 0u : light.At(x + dx, y + dy, z + dz);
            words[i] = position | ((uint)z << 8) | ((uint)_blockRegistry.Get(blocks[blockRow + z], face) << 15);
            words[i + 1] = aoTable[(int)around] | ((blockLight & 15) << 8);
        }
    }

    private static ushort BlockAt(ushort[]?[] neighborhood, int x, int y, int z)
    {
        // At most one cell outside the chunk (-1..16): arithmetic shifts map that to neighbor offsets -1, 0 and 1.
        var blocks = neighborhood[((x >> 4) + 1) * 9 + ((y >> 4) + 1) * 3 + (z >> 4) + 1];
        return blocks != null ? blocks[(x & 15) * 256 + (y & 15) * 16 + (z & 15)] : (ushort)0;
    }

    // Neighborhood slots of this chunk and its six face neighbors.
    private static readonly int[] FaceNeighborhoodSlots = [13, 4, 22, 10, 16, 12, 14];

    // Corner positions of each face (0 or 1 per axis) in the shader's vertex order: top, bottom, +Z, -Z, -X, +X.
    private static ReadOnlySpan<byte> Corners =>
    [
        0, 1, 1,  1, 1, 1,  1, 1, 0,  0, 1, 0,
        0, 0, 0,  1, 0, 0,  1, 0, 1,  0, 0, 1,
        0, 0, 1,  1, 0, 1,  1, 1, 1,  0, 1, 1,
        1, 0, 0,  0, 0, 0,  0, 1, 0,  1, 1, 0,
        0, 0, 0,  0, 0, 1,  0, 1, 1,  0, 1, 0,
        1, 0, 1,  1, 0, 0,  1, 1, 0,  1, 1, 1,
    ];

    /// <summary>
    /// The four packed 2-bit AO levels (0..3, the shader turns them into brightness) for every occupancy of the 3x3
    /// cells in front of a face, 512 entries per direction. Cell (u, v), both 0..2, is bit u * 3 + v with u = x, v = z
    /// for top and bottom, u = y, v = z for -X and +X, and u = x, v = y for +Z and -Z. A vertex counts its two edge
    /// cells and its corner cell; two edge cells hide the corner, which is the darkest level.
    /// </summary>
    private static readonly byte[] AoTables = BuildAoTables();

    private static byte[] BuildAoTables()
    {
        var tables = new byte[6 * 512];
        for (int face = 0; face < 6; face++)
        {
            var (dx, dy, _) = RowMasks.Directions[face];
            int uAxis = dx != 0 ? 1 : 0, vAxis = dx != 0 || dy != 0 ? 2 : 1;
            for (int around = 0; around < 512; around++)
            {
                int packed = 0;
                for (int vertex = 0; vertex < 4; vertex++)
                {
                    int corner = (face * 4 + vertex) * 3;
                    int u = Corners[corner + uAxis] * 2, v = Corners[corner + vAxis] * 2;
                    int side1 = (around >> (u * 3 + 1)) & 1, side2 = (around >> (3 + v)) & 1;
                    int level = side1 + side2 == 2 ? 3 : side1 + side2 + ((around >> (u * 3 + v)) & 1);
                    packed |= level << (2 * vertex);
                }
                tables[face * 512 + around] = (byte)packed;
            }
        }
        return tables;
    }
}
