namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Adaptive residency cap, including indirect commands and chunk metadata.</summary>
public static class MeshSlabBudget
{
    public const ulong UnknownMemoryBudget = 256UL * 1024 * 1024;
    public const ulong ResidencyBudgetDivisor = 4;
    public const int MinimumSlabs = 1;
    /// <summary>
    /// Most indirect commands a page can need. The visible direction groups of a chunk form at most three record ranges
    /// and each range adds at most one command per run it touches, so a chunk needs at most runs + 2 commands.
    /// </summary>
    public const int CommandsPerPage = 3;
    /// <summary>Two command buffers: GPU culling draws in two passes (the CPU path needs only one).</summary>
    public const int CommandBytesPerPage = 2 * CommandsPerPage * 16;

    public static int SlabLimit(ulong? freeBytes, ulong ownedBytes, ulong metadataBytes, int slabBytes, int pagesPerSlab)
    {
        if (slabBytes <= 0 || pagesPerSlab <= 0) throw new ArgumentOutOfRangeException(nameof(slabBytes));
        // Residency includes active meshes, unlike the former one-eighth idle-cache budget.
        // Add our storage back to avoid shrinking the cap in response to our own allocations.
        ulong budget = freeBytes.HasValue ? checked(freeBytes.Value + ownedBytes) / ResidencyBudgetDivisor : UnknownMemoryBudget;
        ulong perSlab = (ulong)slabBytes + (ulong)pagesPerSlab * CommandBytesPerPage;
        ulong slabs = (budget > metadataBytes ? budget - metadataBytes : 0) / perSlab;
        // Always allow one slab. Drivers on unified-memory GPUs (Mesa llvmpipe, some iGPUs) report
        // zero or tiny free dedicated memory; a zero cap would defer every upload forever.
        return (int)Math.Clamp(slabs, MinimumSlabs, int.MaxValue);
    }
}
