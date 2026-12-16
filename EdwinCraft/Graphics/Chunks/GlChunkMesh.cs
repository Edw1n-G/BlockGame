using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Graphics.Chunks;

internal sealed class GlChunkMesh(GlChunkMeshFactory owner, MeshPageAllocator.Allocation allocation, int slot) : IChunkGpuMesh
{
    internal MeshPageAllocator.Allocation Allocation { get; } = allocation;
    internal int Slot { get; } = slot;
    internal bool Disposed { get; private set; }
    /// <summary>Smooth far-terrain triangles (two records each, three vertices) instead of block faces (six vertices).</summary>
    internal bool Smooth { get; init; }
    /// <summary>Direction groups of the records; ungrouped meshes are always drawn whole.</summary>
    internal Core.Terrain.Meshing.FaceGroups Groups { get; init; }
    /// <summary>First record of the skirts (last in the mesh, only needed next to a finer level); -1 without skirts.</summary>
    internal int SkirtStart { get; init; } = -1;
    public ulong AllocatedBytes => (ulong)((Allocation.FaceCount + owner.Allocator.FacesPerPage - 1) / owner.Allocator.FacesPerPage) * (ulong)owner.Allocator.FacesPerPage * 8;
    public bool CanReuse => false;
    public void Dispose()
    {
        if (Disposed) return;
        owner.Release(this);
        Disposed = true;
    }
}
