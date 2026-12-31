using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Meshes blocky far-terrain chunks (LOD 1 and up), where each block covers 2^n world blocks per axis. Same face
/// culling as LOD0 (<see cref="RowMasks"/>), without AO, light or see-through blocks, so a face is one word. Octree chunks from the generator
/// (with <see cref="ChunkData.BorderAir"/>) also get skirts at the borders where a finer level can meet them. Generated chunks bring the cells
/// around them along (<see cref="ChunkData.BorderAir"/>); others look up their neighbors at the chunk's own level.
/// </summary>
public class CoarseLodMesher : BaseMesher
{
    public CoarseLodMesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : this(position, chunkData, provider, blockRegistry, null) { }

    /// <param name="skirts">Add skirts; by default only octree chunks from the generator get them.</param>
    internal CoarseLodMesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
        BlockRegistry? blockRegistry, Action? snapshotsCaptured, bool? skirts = null)
    : base(provider, blockRegistry)
    {
        if (position.LodLevel == 0) throw new ArgumentException("LOD0 chunks use Lod0Mesher.", nameof(position));
        ChunkPosition = position;
        SourceChunkData = chunkData;
        // Capture before borrowing blocks: an edit during capture conservatively rejects this build.
        SourceMeshRevision = chunkData.MeshRevision;
        // Scale local blocks by 2^n before translating to world coordinates.
        int scale = 1 << position.LodLevel;
        model = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(
            new Vector3(position.X * 16 * scale, position.Y * 16 * scale, position.Z * 16 * scale));
        if (chunkData.Blocks is not { } blocks) return;
        if (chunkData.BorderAir is { } border) { Build(blocks, border, skirts ?? true); return; }
        var neighborhood = RowMasks.Neighborhood(_provider, position, blocks);
        snapshotsCaptured?.Invoke();
        Span<uint> air = stackalloc uint[RowMasks.Length];
        RowMasks.BuildAir(neighborhood, air);
        Build(blocks, air, skirts ?? false);
    }

    // Row bits (z + 1) of the cells next to the planes z = 8 and z = 16, and z = 0 and z = 8.
    private const uint SkirtZPlus = (1u << 8) | (1u << 16), SkirtZMinus = (1u << 1) | (1u << 9);

    private void Build(ushort[] blocks, ReadOnlySpan<uint> air, bool skirts)
    {
        Span<int> starts = stackalloc int[FaceGroups.Count + 1];
        var shadows = new ShadowQuads(stackalloc ushort[ShadowQuads.Length]);
        bool[] letsLightThrough = _blockRegistry.LetsLightThrough;
        ushort[] plants = _blockRegistry.FarPlantLayers;
        for (int group = 0; group < FaceGroups.Count; group++)
        {
            starts[group] = (int)_faceCount;
            int face = FaceGroups.StorageOrder[group];
            var direction = RowMasks.Directions[face];
            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
            {
                uint solid = ~air[RowMasks.Index(x, y)] & RowMasks.Interior;
                uint visible = solid & RowMasks.Toward(air, x, y, direction);
                // Skirts: faces between two solid cells at the chunk's faces and its octant borders, where a finer
                // level may be on the other side and have air there; without them the camera (always on the finer
                // side) would see through the rock. A face belongs to its cell's octant, so it hides with that octant.
                if (skirts)
                {
                    uint border = direction.X > 0 ? (x is 7 or 15 ? RowMasks.Interior : 0)
                        : direction.X < 0 ? (x is 0 or 8 ? RowMasks.Interior : 0)
                        : direction.Y > 0 ? (y is 7 or 15 ? RowMasks.Interior : 0)
                        : direction.Y < 0 ? (y is 0 or 8 ? RowMasks.Interior : 0)
                        : direction.Z > 0 ? SkirtZPlus : SkirtZMinus;
                    if (border != 0) visible |= solid & border & PartlyAir(air, x, y, direction);
                }
                if (visible == 0) continue;
                var words = AppendFaces(BitOperations.PopCount(visible), words: 1);
                uint position = (uint)x | ((uint)y << 4) | ((uint)face << 12), casting = visible >> 1;
                for (int i = 0; visible != 0; visible &= visible - 1, i++)
                {
                    int z = BitOperations.TrailingZeroCount(visible) - 1;
                    ushort block = blocks[x * 256 + y * 16 + z];
                    words[i] = position | ((uint)z << 8) | ((plants[block] is var layer and not BlockRegistry.NoLayer ? layer : (uint)_blockRegistry.Get(block, face)) << 15);
                    if (letsLightThrough[block]) casting &= ~(1u << z);
                }
                shadows.Add(face, x, y, casting);
            }
        }
        starts[FaceGroups.Count] = (int)_faceCount;
        Groups = new FaceGroups(starts);
        AddShadowQuads(shadows, [], size: 8);
    }

    /// <summary>
    /// Which cells next to the row (x, y) toward a direction may hold air at a finer level although they are solid here. A
    /// cell is what the terrain is at its lowest corner, so the surface cuts through it when one of the cells after it
    /// along the other two axes, which stand for its other corners, is air.
    /// </summary>
    private static uint PartlyAir(ReadOnlySpan<uint> air, int x, int y, (int X, int Y, int Z) direction)
    {
        if (direction.Z != 0)
            return RowMasks.Toward(air, x + 1, y, direction) | RowMasks.Toward(air, x, y + 1, direction) | RowMasks.Toward(air, x + 1, y + 1, direction);
        uint next = direction.X != 0 ? RowMasks.Toward(air, x, y + 1, direction) : RowMasks.Toward(air, x + 1, y, direction);
        return next | (next | RowMasks.Toward(air, x, y, direction)) >> 1;
    }

    internal override MeshFormat Format => MeshFormat.FarFaces;
}

/// <summary>Meshes LOD 1 chunks, where each block covers 2x2x2 world blocks.</summary>
public sealed class Lod1Mesher : CoarseLodMesher
{
    public Lod1Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : base(position, chunkData, provider, blockRegistry) { }

    internal Lod1Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
        BlockRegistry? blockRegistry, Action? snapshotsCaptured)
        : base(position, chunkData, provider, blockRegistry, snapshotsCaptured) { }
}

/// <summary>Meshes LOD 2 chunks, where each block covers 4x4x4 world blocks.</summary>
public sealed class Lod2Mesher : CoarseLodMesher
{
    public Lod2Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : base(position, chunkData, provider, blockRegistry) { }

    internal Lod2Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
        BlockRegistry? blockRegistry, Action? snapshotsCaptured)
        : base(position, chunkData, provider, blockRegistry, snapshotsCaptured) { }
}
