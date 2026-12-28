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
        ulong reserved = (ulong)slab + (ulong)slab / 4096 * MeshSlabBudget.CommandBytesPerRun + metadata;
        int before = MeshSlabBudget.SlabLimit(free, 0, metadata, slab);
        Assert.Equal(62, before);
        Assert.Equal(before, MeshSlabBudget.SlabLimit(free - reserved, reserved, metadata, slab));
        // A zero or tiny report must still leave some room so uploads can make progress.
        Assert.Equal(2, MeshSlabBudget.SlabLimit(0, 0, metadata, slab));
        Assert.Equal(2, MeshSlabBudget.SlabLimit(32UL * 1024 * 1024, 0, metadata, slab));
        Assert.Equal(3, MeshSlabBudget.SlabLimit(null, 0, metadata, slab));
    }
}
