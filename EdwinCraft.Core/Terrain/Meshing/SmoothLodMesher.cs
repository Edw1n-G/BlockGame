using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Mesh of a smooth far-terrain chunk. The generator already built the triangles from the density field
/// (<see cref="SurfaceNets"/>, <see cref="ChunkData.SmoothTriangles"/>), so this only hands them
/// on; a chunk without a surface gives an empty mesh, which still marks the chunk as resident.
/// </summary>
public sealed class SmoothLodMesher : BaseMesher
{
    public SmoothLodMesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : base(provider, blockRegistry)
    {
        if (!chunkData.IsSmooth) throw new ArgumentException("Not a smooth chunk.", nameof(chunkData));
        ChunkPosition = position;
        SourceChunkData = chunkData;
        SourceMeshRevision = chunkData.MeshRevision;
        if (chunkData.SmoothTriangles is { Count: > 0 } triangles)
        {
            UseRecords(triangles);
            if (chunkData.SmoothSkirtStart is { } skirts) SkirtStart = skirts / 2;
            Groups = chunkData.SmoothGroups;
        }
        int scale = 1 << position.LodLevel;
        model = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(
            new Vector3(position.X * 16 * scale, position.Y * 16 * scale, position.Z * 16 * scale));
    }

    internal override MeshFormat Format => MeshFormat.Smooth;
}
