using Silk.NET.Maths;

namespace EdwinCraft.Core.PhysicsSystem;

/// <summary>A voxel ray hit, including the block's world coordinates and entered-face normal.</summary>
public struct BlockResult
{ 
    public bool Hit;
    /// <summary>World coordinates of the hit block.</summary>
    public Vector3D<int> HitPosition;
    /// <summary>Normal of the entered block face, pointing back along the ray.</summary>
    public Vector3D<int> HitNormal;
    /// <summary>Height of the hit point within its block, 0 (bottom) to 1.</summary>
    public float HitHeight;
}
