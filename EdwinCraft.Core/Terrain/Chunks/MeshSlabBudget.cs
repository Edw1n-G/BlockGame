namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Adaptive residency cap, including indirect commands and chunk metadata.</summary>
public static class MeshSlabBudget
{
    public const ulong UnknownMemoryBudget = 256UL * 1024 * 1024;
    public const ulong ResidencyBudgetDivisor = 4;
    public const int MinimumSlabs = 1;

    public static int SlabLimit(ulong? freeBytes, ulong ownedBytes, ulong metadataBytes, int slabBytes, int pagesPerSlab)
    {
        if (slabBytes <= 0 || pagesPerSlab <= 0) throw new ArgumentOutOfRangeException(nameof(slabBytes));
        // Residency includes active meshes, unlike the former one-eighth idle-cache budget.
        // Add our storage back to avoid shrinking the cap in response to our own allocations.
        ulong budget = freeBytes.HasValue ? checked(freeBytes.Value + ownedBytes) / ResidencyBudgetDivisor : UnknownMemoryBudget;
        ulong perSlab = (ulong)slabBytes + (ulong)pagesPerSlab * 16;
        ulong slabs = (budget > metadataBytes ? budget - metadataBytes : 0) / perSlab;
        // Always allow one slab. Drivers on unified-memory GPUs (Mesa llvmpipe, some iGPUs) report
        // zero or tiny free dedicated memory; a zero cap would defer every upload forever.
        return (int)Math.Clamp(slabs, MinimumSlabs, int.MaxValue);
    }
}
