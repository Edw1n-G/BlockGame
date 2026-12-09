using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Tests;

/// <summary>
/// Hosting and joining in one process means two engines side by side: objects of one engine must never pick up the
/// other's settings or blocks from the active context.
/// </summary>
public class NoGlobalFallbackTests
{
    [Fact]
    public void ABareProviderUsesDefaultsNotTheActiveEngine()
    {
        using var session = new EngineSession(new GameSettings { MaxChunkMeshesInRam = 7 });
        using (session.Context.Activate())
        {
            using var bare = new ChunkProvider(NullChunkGpuMeshFactory.Instance);
            Assert.Equal(new GameSettings().MaxChunkMeshesInRam, bare.Settings.MaxChunkMeshesInRam);
            Assert.Null(bare.BlockRegistry);
        }
        Assert.Same(session.BlockRegistry, session.ChunkProvider.BlockRegistry);
    }

    [Fact]
    public void GeneratorsAndMeshersNeedTheirEngineExplicitly()
    {
        using var session = new EngineSession(new GameSettings());
        Assert.Throws<ArgumentNullException>(() => new TerrainGenerator(session.Context.NoiseCalculator, null!, session.BlockRegistry));
        var coord = new ChunkCoord(0, 0, 0, 0);
        Assert.Throws<ArgumentNullException>(() => new Lod0Mesher(coord, new ChunkData(coord), session.ChunkProvider, null!));
    }

    [Fact]
    public void ANoiseCalculatorWithoutSettingsUsesTheDefaultsNotTheActiveEngine()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1234 });
        using (session.Context.Activate())
        {
            using var calculator = new NoiseCalculator();
            Assert.Equal(GameSettings.DefaultWorldtype, calculator.CurrentNodeTree);
        }
    }
}
