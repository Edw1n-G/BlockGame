using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Engine;

/// <summary>Owns an isolated engine context for gameplay, tests, or benchmarks.</summary>
public class EngineSession : IDisposable
{
    public EngineContext Context { get; }
    /// <summary>Documents the caller's headless intent; this flag does not create or disable GPU resources.</summary>
    public bool IsHeadless { get; }

    public GameSettings Settings => Context.Settings;
    public ChunkProvider ChunkProvider => Context.ChunkProvider;
    public World World => Context.World;
    public Physics Physics => Context.Physics;
    public Raycaster Raycaster => Context.Raycaster;
    public TerrainGenerator TerrainGenerator => Context.TerrainGenerator;
    public JobScheduler JobScheduler => Context.JobScheduler;
    public BlockRegistry BlockRegistry => Context.BlockRegistry;
    public EdwinCraft.Core.Rules.BlockRules Rules => Context.Rules;
    public CoreAvailability CoreAvailability => Context.CoreAvailability;

     public EngineSession(EngineContext? context = null, bool isHeadless = true)
    {
        Context = context ?? new EngineContext(NullChunkGpuMeshFactory.Instance);
        IsHeadless = isHeadless;
    }

    public EngineSession(GameSettings settings, bool startScheduler = false, bool isHeadless = true)
    {
        Context = new EngineContext(NullChunkGpuMeshFactory.Instance, settings: settings, startJobScheduler: startScheduler);
        IsHeadless = isHeadless;
    }

    /// <summary>Activates this session's context for the current async flow.</summary>
    public IDisposable Activate()
    {
        return Context.Activate();
    }

    public void Dispose()
    {
        Context.Dispose();
    }
}
