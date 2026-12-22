using EdwinCraft.Core.Terrain.Chunks;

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
        Assert.Equal(62, before);
        Assert.Equal(before, MeshSlabBudget.SlabLimit(free - reserved, reserved, metadata, slab, pages));
        // A zero or tiny report must still leave room for one slab so uploads can make progress.
        Assert.Equal(1, MeshSlabBudget.SlabLimit(0, 0, metadata, slab, pages));
        Assert.Equal(1, MeshSlabBudget.SlabLimit(32UL * 1024 * 1024, 0, metadata, slab, pages));
        Assert.Equal(3, MeshSlabBudget.SlabLimit(null, 0, metadata, slab, pages));
    }
}
