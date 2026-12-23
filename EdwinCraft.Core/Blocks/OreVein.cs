namespace EdwinCraft.Core.Blocks;

/// <summary>
/// How an ore block generates (block JSON <c>"ore"</c>): <see cref="VeinsPerChunk"/> veins per 16-block chunk on
/// average, each about <see cref="VeinSize"/> blocks, only between world heights <see cref="MinY"/> and
/// <see cref="MaxY"/>. Veins only replace stone (see <c>OrePlacer</c>). <see cref="Seed"/> decides where they lie. It is
/// not the block id, because ids shift whenever a block is added, and then every chunk nobody has built in would get its
/// ore somewhere else.
/// </summary>
public sealed record OreVein(ushort BlockId, float VeinsPerChunk, int VeinSize, int MinY, int MaxY, int Seed)
{
    /// <summary>Largest vein; keeps one vein inside a chunk's neighbourhood and generation cheap.</summary>
    public const int MaxVeinSize = 32;

    internal static OreVein From(ushort blockId, string blockName, BlockDefinitionLoader.OreFile file, string sourcePath)
    {
        if (!(file.VeinsPerChunk >= 0) || file.VeinsPerChunk > 64)
            throw new InvalidDataException($"ore.veinsPerChunk must be 0..64 in {sourcePath}");
        if (file.VeinSize < 1 || file.VeinSize > MaxVeinSize)
            throw new InvalidDataException($"ore.veinSize must be 1..{MaxVeinSize} in {sourcePath}");
        if (file.MinY > file.MaxY)
            throw new InvalidDataException($"ore.minY must not be above ore.maxY in {sourcePath}");
        return new OreVein(blockId, file.VeinsPerChunk, file.VeinSize, file.MinY, file.MaxY,
            file.Seed ?? SeedFrom(blockName));
    }

    // FNV-1a: the same number on every machine and in every run, unlike string.GetHashCode.
    private static int SeedFrom(string name)
    {
        uint hash = 2166136261;
        foreach (char c in name) hash = unchecked((hash ^ c) * 16777619);
        return (int)hash;
    }
}
