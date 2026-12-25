using Silk.NET.Maths;

namespace EdwinCraft.Core.PhysicsSystem;

/// <summary>Exposes voxel raycasting for one engine instance.</summary>
public interface IPhysics
{
    Raycaster Raycaster { get; }
    BlockResult Raycast(Vector3D<float> start, Vector3D<float> dir, float maxDist);
}

/// <summary>Raycasting through the blocks of one engine.</summary>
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
}
