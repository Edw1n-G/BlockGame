using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Graphics.Chunks;

internal sealed class ChunkMesh(ChunkMeshFactory owner, MeshPageAllocator.Allocation allocation) : IChunkGpuMesh
{
    internal MeshPageAllocator.Allocation Allocation { get; } = allocation;
    /// <summary>Smooth far-terrain triangles (two records each, three vertices) instead of block faces (six vertices).</summary>
    internal bool Smooth { get; init; }
    /// <summary>Direction groups of the records; ungrouped meshes are always drawn whole.</summary>
    internal Core.Terrain.Meshing.FaceGroups Groups { get; init; }
    /// <summary>First record of the skirts (last in the mesh, only needed next to a finer level); -1 without skirts.</summary>
    internal int SkirtStart { get; init; } = -1;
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
