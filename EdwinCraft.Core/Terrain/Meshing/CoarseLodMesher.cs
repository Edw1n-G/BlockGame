using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Meshes blocky far-terrain chunks (LOD 1 and up), where each block covers 2^n world blocks per axis. Same face
/// culling as LOD0 (<see cref="RowMasks"/>), without AO, light or see-through blocks. Generated chunks bring the cells
/// around them along (<see cref="ChunkData.BorderAir"/>); others look up their neighbors at the chunk's own level.
/// </summary>
public class CoarseLodMesher : BaseMesher
{
    public CoarseLodMesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : this(position, chunkData, provider, blockRegistry, null) { }

    internal CoarseLodMesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
        BlockRegistry? blockRegistry, Action? snapshotsCaptured)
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
        if (chunkData.BorderAir is { } border) { Build(blocks, border); return; }
        var neighborhood = RowMasks.Neighborhood(_provider, position, blocks);
        snapshotsCaptured?.Invoke();
        Span<uint> air = stackalloc uint[RowMasks.Length];
        RowMasks.BuildAir(neighborhood, air);
        Build(blocks, air);
    }

    private void Build(ushort[] blocks, ReadOnlySpan<uint> air)
    {
        Span<int> starts = stackalloc int[FaceGroups.Count + 1];
        for (int group = 0; group < FaceGroups.Count; group++)
        {
            starts[group] = (int)_faceCount;
            int face = FaceGroups.StorageOrder[group];
            var direction = RowMasks.Directions[face];
            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
            {
                uint visible = ~air[RowMasks.Index(x, y)] & RowMasks.Interior & RowMasks.Toward(air, x, y, direction);
                if (visible == 0) continue;
                var words = AppendFaces(BitOperations.PopCount(visible));
                uint position = (uint)x | ((uint)y << 4) | ((uint)face << 12);
                for (int i = 0; visible != 0; visible &= visible - 1, i += 2)
                {
                    int z = BitOperations.TrailingZeroCount(visible) - 1;
                    words[i] = position | ((uint)z << 8) | ((uint)_blockRegistry.Get(blocks[x * 256 + y * 16 + z], face) << 15);
                    words[i + 1] = 0;
                }
            }
        }
        starts[FaceGroups.Count] = (int)_faceCount;
        Groups = new FaceGroups(starts);
    }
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
