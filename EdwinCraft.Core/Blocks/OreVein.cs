namespace EdwinCraft.Core.Blocks;

/// <summary>
/// How an ore block generates (block JSON <c>"ore"</c>): <see cref="VeinsPerChunk"/> veins per 16-block chunk on
/// average, each about <see cref="VeinSize"/> blocks, only between world heights <see cref="MinY"/> and
/// <see cref="MaxY"/>. Veins only replace stone (see <c>OrePlacer</c>).
/// </summary>
public sealed record OreVein(ushort BlockId, float VeinsPerChunk, int VeinSize, int MinY, int MaxY)
{
    /// <summary>Largest vein; keeps one vein inside a chunk's neighbourhood and generation cheap.</summary>
    public const int MaxVeinSize = 32;

    internal static OreVein From(ushort blockId, BlockDefinitionLoader.OreFile file, string sourcePath)
    {
        if (!(file.VeinsPerChunk >= 0) || file.VeinsPerChunk > 64)
            throw new InvalidDataException($"ore.veinsPerChunk must be 0..64 in {sourcePath}");
        if (file.VeinSize < 1 || file.VeinSize > MaxVeinSize)
            throw new InvalidDataException($"ore.veinSize must be 1..{MaxVeinSize} in {sourcePath}");
        if (file.MinY > file.MaxY)
            throw new InvalidDataException($"ore.minY must not be above ore.maxY in {sourcePath}");
        return new OreVein(blockId, file.VeinsPerChunk, file.VeinSize, file.MinY, file.MaxY);
    }
}
