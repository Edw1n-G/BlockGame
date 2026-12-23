using EdwinCraft.Core.Engine;
using Silk.NET.Maths;

namespace EdwinCraft.Core.PhysicsSystem;

/// <summary>Exposes voxel raycasting for one engine instance.</summary>
public interface IPhysics
{
    Raycaster Raycaster { get; }
    BlockResult Raycast(Vector3D<float> start, Vector3D<float> dir, float maxDist);
}

/// <summary>Provides instance-based raycasting and a static facade for the active engine.</summary>
public class Physics : IPhysics
{
    private readonly Raycaster _raycaster;

    public Physics(Raycaster raycaster)
    {
        _raycaster = raycaster ?? throw new ArgumentNullException(nameof(raycaster));
    }

    public Raycaster Raycaster => _raycaster;

    /// <param name="fluids">Whether the ray ends at a fluid too.</param>
    public BlockResult CastRay(Vector3D<float> start, Vector3D<float> dir, float maxDist, bool fluids = false)
    {
        return _raycaster.CastBlockRay(start, dir, maxDist, fluids);
    }

    /// <inheritdoc/>
    BlockResult IPhysics.Raycast(Vector3D<float> start, Vector3D<float> dir, float maxDist)
    {
        return CastRay(start, dir, maxDist);
    }

    // =========================================================================
    // Static facade for the active engine context.
    // =========================================================================

    private static Physics? _activeInstance;

    /// <summary>Resolves physics from the active context or the explicitly initialized fallback.</summary>
    public static Physics Current =>
        EngineContext.Current?.Physics ?? _activeInstance ?? throw new InvalidOperationException("Physics has not been initialized.");

    public static void Initialize(Raycaster raycaster)
    {
        _activeInstance = new Physics(raycaster);
    }

    public static void SetActive(Physics physics)
    {
        _activeInstance = physics;
    }

    public static BlockResult Raycast(Vector3D<float> start, Vector3D<float> dir, float maxDist)
    {
        return Current.CastRay(start, dir, maxDist);
    }
}