using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// <see cref="IForestTerrain"/> over the loaded chunks of a <see cref="ChunkProvider"/>: trees grow on the blocks with
/// the grass, dirt and snow roles or tagged <c>tag:dirt</c>, and stand on anything solid.
/// </summary>
public sealed class ChunkForestTerrain(ChunkProvider provider, BlockRegistry registry) : IForestTerrain
{
    private readonly ushort _grass = registry.GetRoleBlock(BlockRoles.Grass);
    private readonly ushort _dirt = registry.GetRoleBlock(BlockRoles.Dirt);
    private readonly ushort _snow = registry.GetRoleBlock(BlockRoles.Snow);

    public ushort? BlockIfLoaded(int x, int y, int z)
    {
        var data = provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z));
        if (data is null) return null;
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        return data.GetBlock(lx, ly, lz);
    }

    public bool IsSoil(ushort block) => block != 0 && (block == _grass || block == _dirt || block == _snow || registry.HasTag(block, "tag:dirt"));
    public bool IsSolid(ushort block) => registry.IsSolid(block);
    public bool IsFluid(ushort block) => registry.IsFluid(block);
}
