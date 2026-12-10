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

namespace EdwinCraft.Core.Engine;

/// <summary>Owns the subsystems and lifetime of one engine instance.</summary>
public class EngineContext : IDisposable
{
    private static readonly AsyncLocal<EngineContext?> _currentContext = new();
    private static EngineContext? _globalContext;

    /// <summary>Resolves the context for the current async flow, falling back to the process-wide context.</summary>
    public static EngineContext? Current
    {
        get => _currentContext.Value ?? _globalContext;
        set => _currentContext.Value = value;
    }

    public static void SetGlobal(EngineContext? context)
    {
        _globalContext = context;
    }

    /// <summary>Activates this context for the current async flow until the returned scope is disposed.</summary>
    public IDisposable Activate()
    {
        return new ContextScope(this);
    }

    /// <summary>Activates a context for the current async flow until the returned scope is disposed.</summary>
    public static IDisposable Use(EngineContext context)
    {
        return new ContextScope(context);
    }

    private sealed class ContextScope : IDisposable
    {
        private readonly EngineContext? _previous;

        public ContextScope(EngineContext context)
        {
            _previous = _currentContext.Value;
            _currentContext.Value = context;
        }

        public void Dispose()
        {
            _currentContext.Value = _previous;
        }
    }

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
        int? workerCores = null)
    {
        Settings = settings ?? new GameSettings();
        CoreAvailability = coreAvailability ?? new CoreAvailability();
        BlockRegistry = blockRegistry ?? new BlockRegistry();

        if (!BlockRegistry.IsInitialized)
        {
            BlockRegistry.InitializeHeadless();
        }

        NoiseCalculator = noiseCalculator ?? new NoiseCalculator(Settings);
        TerrainGenerator = terrainGenerator ?? new TerrainGenerator(NoiseCalculator, Settings, BlockRegistry);
        JobScheduler = jobScheduler ?? new JobScheduler();
        ChunkProvider = chunkProvider ?? new ChunkProvider(gpuMeshFactory, JobScheduler, Settings);
        ChunkProvider.BlockRegistry ??= BlockRegistry;
        Raycaster = raycaster ?? new Raycaster(ChunkProvider, BlockRegistry);
        Physics = physics ?? new Physics(Raycaster);
        World = world ?? new World(ChunkProvider, BlockRegistry);
        Rules = new EdwinCraft.Core.Rules.BlockRules(World, BlockRegistry);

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

        if (ReferenceEquals(_globalContext, this))
        {
            _globalContext = null;
        }
        if (ReferenceEquals(_currentContext.Value, this))
        {
            _currentContext.Value = null;
        }
        return true;
    }

    public void Dispose() => Shutdown();
}
