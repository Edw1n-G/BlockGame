using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Jobs;

/// <summary>Provides generation, chunk storage, and block definitions to scheduler jobs.</summary>
public class JobContext
{
    public TerrainGenerator TerrainGen { get; }
    public ChunkProvider Provider { get; }
    public BlockRegistry BlockRegistry { get; }

    public JobContext(TerrainGenerator terrainGen, ChunkProvider provider, BlockRegistry? blockRegistry = null)
    {
        TerrainGen = terrainGen;
        Provider = provider;
        BlockRegistry = blockRegistry ?? EngineContext.Current?.BlockRegistry ?? BlockDefinitionLoader.Current;
        
        if (BlockRegistry == null)
        {
            throw new InvalidOperationException("JobContext: BlockRegistry konnte nicht gefunden werden.");
        }
    }
}
