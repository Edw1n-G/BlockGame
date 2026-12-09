using System.Runtime.InteropServices;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

public class MeshSlabBudgetTests
{
    [Fact]
    public void BudgetIncludesCompanionBuffersAndIsStableAcrossAllocation()
    {
        const ulong free = 16UL * 1024 * 1024 * 1024;
        const ulong metadata = 131072;
        const int slab = 64 * 1024 * 1024;
        int pages = slab / (512 * 8);
        ulong reserved = (ulong)slab + (ulong)pages * 16 + metadata;
        int before = MeshSlabBudget.SlabLimit(free, 0, metadata, slab, pages);
        Assert.Equal(63, before);
        Assert.Equal(before, MeshSlabBudget.SlabLimit(free - reserved, reserved, metadata, slab, pages));
        // A zero or tiny report must still leave room for one slab so uploads can make progress.
        Assert.Equal(1, MeshSlabBudget.SlabLimit(0, 0, metadata, slab, pages));
        Assert.Equal(1, MeshSlabBudget.SlabLimit(32UL * 1024 * 1024, 0, metadata, slab, pages));
        Assert.Equal(3, MeshSlabBudget.SlabLimit(null, 0, metadata, slab, pages));
    }

    [Fact]
    public void GpuStructuresMatchNonIndexedIndirectAndStd430Layouts()
    {
        Assert.Equal(16, Marshal.SizeOf<MeshDrawCommand>());
        var commands = new[] { new MeshDrawCommand(12, 1, 3072, 17) };
        Assert.Equal(new uint[] { 12, 1, 3072, 17 }, MemoryMarshal.Cast<MeshDrawCommand, uint>(commands).ToArray());
        Assert.Equal(32, Marshal.SizeOf<GlChunkMeshFactory.ChunkTransform>());
        Assert.Equal(16, (int)Marshal.OffsetOf<GlChunkMeshFactory.ChunkTransform>("HiddenOctants"));
        // std430: ivec3 origin at 0, float scale packed into its fourth slot at 12 (shader.vert ChunkTransform).
        Assert.Equal(12, (int)Marshal.OffsetOf<GlChunkMeshFactory.ChunkTransform>("Scale"));
    }
}
