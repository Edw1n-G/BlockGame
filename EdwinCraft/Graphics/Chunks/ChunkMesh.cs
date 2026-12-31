using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Graphics.Chunks;

internal sealed class ChunkMesh(ChunkMeshFactory owner, MeshPageAllocator.Allocation allocation) : IChunkGpuMesh
{
    internal MeshPageAllocator.Allocation Allocation { get; } = allocation;
    internal MeshFormat Format { get; init; }
    /// <summary>First record of the quads that cast shadows, and how many words there are.</summary>
    internal int ShadowStart { get; init; }
    internal int ShadowCount { get; init; }
    /// <summary>Direction groups, see <see cref="MeshUpload.Groups"/>; ungrouped meshes are always drawn whole.</summary>
    internal Core.Terrain.Meshing.FaceGroups Groups { get; init; }
    /// <summary>First record of the skirts (last in the mesh, only needed next to a finer level); -1 without skirts.</summary>
    internal int SkirtStart { get; init; } = -1;
    /// <summary>Quads of block models right after the groups.</summary>
    internal int ModelCount { get; init; }
    internal int ModelDetailCount { get; init; }
    internal uint[]? ModelBlocks { get; init; }
    public ulong AllocatedBytes => (ulong)((Allocation.FaceCount + owner.Allocator.FacesPerPage - 1) / owner.Allocator.FacesPerPage) * (ulong)owner.Allocator.FacesPerPage * 8;
    public bool CanReuse => false;
    private bool _disposed;
    public void Dispose()
    {
        if (_disposed) return;
        owner.Release(this);
        _disposed = true;
    }
}
