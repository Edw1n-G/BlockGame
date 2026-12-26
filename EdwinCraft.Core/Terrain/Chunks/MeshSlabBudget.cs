namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Adaptive residency cap, including indirect commands and chunk metadata.</summary>
public static class MeshSlabBudget
{
    public const ulong UnknownMemoryBudget = 256UL * 1024 * 1024;
    public const ulong ResidencyBudgetDivisor = 4;
    /// <summary>Room there is in any case, with at least one slab.</summary>
    public const int MinimumBytes = 128 * 1024 * 1024;
    /// <summary>
    /// Most indirect commands per run of pages. The visible direction groups of a chunk form at most three record ranges,
    /// its skirts one more, and a range adds at most one command per run it touches.
    /// </summary>
    public const int CommandsPerRun = 4;
    /// <summary>Two command buffers, as GPU culling draws in two passes, of 16 bytes per command.</summary>
    public const int CommandBytesPerRun = 2 * CommandsPerRun * 16;
    /// <summary>What a mesh takes at least on average; a slab full of such meshes needs the most commands.</summary>
    private const int BytesPerRun = 4096;

    public static int SlabLimit(ulong? freeBytes, ulong ownedBytes, ulong metadataBytes, int slabBytes)
    {
        if (slabBytes <= 0) throw new ArgumentOutOfRangeException(nameof(slabBytes));
        // Residency includes active meshes, unlike the former one-eighth idle-cache budget.
        // Add our storage back to avoid shrinking the cap in response to our own allocations.
        ulong budget = freeBytes.HasValue ? checked(freeBytes.Value + ownedBytes) / ResidencyBudgetDivisor : UnknownMemoryBudget;
        ulong perSlab = (ulong)slabBytes + (ulong)slabBytes / BytesPerRun * CommandBytesPerRun;
        ulong slabs = (budget > metadataBytes ? budget - metadataBytes : 0) / perSlab;
        // Drivers on unified-memory GPUs (Mesa llvmpipe, some iGPUs) report zero or tiny free dedicated memory; a zero
        // cap would defer every upload forever.
        return (int)Math.Clamp(slabs, (ulong)Math.Max(1, MinimumBytes / slabBytes), int.MaxValue);
    }
}
