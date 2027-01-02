using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Engine;

/// <summary>Owns the subsystems and lifetime of one engine instance.</summary>
public class EngineContext : IDisposable
{
    public GameSettings Settings { get; }
    public CoreAvailability CoreAvailability { get; }
    public BlockRegistry BlockRegistry { get; }
    public NoiseCalculator NoiseCalculator { get; }
    public TerrainGenerator TerrainGenerator { get; }
    public JobScheduler JobScheduler { get; }
    public ChunkProvider ChunkProvider { get; }
    public Raycaster Raycaster { get; }
    public Physics Physics { get; }
    public World World { get; }
    /// <summary>What breaking and placing blocks does, and how the world changes by itself (grass regrowth).</summary>
    public EdwinCraft.Core.Rules.BlockRules Rules { get; }
    /// <summary>Disk store for edited chunks, present when <see cref="GameSettings.SaveDirectory"/> is set.</summary>
    public ChunkStore? ChunkStore { get; }

    public EngineContext(
        IChunkGpuMeshFactory gpuMeshFactory,
        GameSettings? settings = null,
        CoreAvailability? coreAvailability = null,
        BlockRegistry? blockRegistry = null,
        NoiseCalculator? noiseCalculator = null,
        TerrainGenerator? terrainGenerator = null,
        JobScheduler? jobScheduler = null,
        ChunkProvider? chunkProvider = null,
        Raycaster? raycaster = null,
        Physics? physics = null,
        World? world = null,
        bool startJobScheduler = false,
        int? workerCores = null,
        PlanetAtlas? planet = null)
    {
        Settings = settings ?? new GameSettings();
        CoreAvailability = coreAvailability ?? new CoreAvailability();
        BlockRegistry = blockRegistry ?? new BlockRegistry();

        if (!BlockRegistry.IsInitialized)
        {
            BlockRegistry.InitializeHeadless();
        }

        NoiseCalculator = noiseCalculator ?? new NoiseCalculator(Settings);
        TerrainGenerator = terrainGenerator ?? new TerrainGenerator(NoiseCalculator, Settings, BlockRegistry, planet);
        JobScheduler = jobScheduler ?? new JobScheduler();
        ChunkProvider = chunkProvider ?? new ChunkProvider(gpuMeshFactory, JobScheduler, Settings);
        ChunkProvider.BlockRegistry ??= BlockRegistry;
        Raycaster = raycaster ?? new Raycaster(ChunkProvider, BlockRegistry);
        Physics = physics ?? new Physics(Raycaster);
        World = world ?? new World(ChunkProvider, BlockRegistry);
        if (TerrainGenerator.Current is not null) World.Current ??= TerrainGenerator.CurrentAt;
        Rules = new EdwinCraft.Core.Rules.BlockRules(World, BlockRegistry);
        if (planet is not null) (Rules.LowestY, Rules.HighestY) = (TerrainGenerator.Deep is null ? PlanetGround.Mantle : Terrain.Planet.Deep.DeepMap.Bottom, PlanetGround.Ceiling);

        if (Settings.SaveDirectory is { } saveRoot)
        {
            ChunkStore = new ChunkStore(ChunkStore.WorldDirectory(saveRoot, Settings.Seed, Settings.Worldtype), BlockRegistry);
            ChunkProvider.Store ??= ChunkStore;
        }

        if (startJobScheduler)
        {
            var jobContext = new JobContext(TerrainGenerator, ChunkProvider, BlockRegistry);
            int cores = workerCores ?? CoreAvailability.GetCores();
            JobScheduler.Start(cores, jobContext);
        }
    }

    public bool Shutdown(TimeSpan? timeout = null)
    {
        if (!JobScheduler.Stop(timeout)) return false;
        // Provider disposal queues saves for edited chunks; the store then finishes writing them.
        ChunkProvider.Dispose();
        ChunkStore?.Dispose();
        NoiseCalculator.Dispose();
        BlockRegistry.Dispose();
        return true;
    }

    public void Dispose() => Shutdown();
}
