using EdwinCraft.Core.Common;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace EdwinCraft.Graphics;

/// <summary>Tests chunk bounds against the six view-frustum planes.</summary>
public struct Frustum
{
    public Plane TopFace;
    
    public Plane BottomFace;

    public Plane RightFace;
    
    public Plane LeftFace;

    public Plane FarFace;
    
    public Plane NearFace;
    
    public readonly bool IsInFrustum(ChunkCoord chunk) => IsInFrustum(chunk, null);

    /// <summary>
    /// Tests a chunk at its copy nearest <paramref name="wrapReference"/> on a wrap-around world
    /// (the copy the shader draws); null tests the canonical position.
    /// </summary>
    public readonly bool IsInFrustum(ChunkCoord chunk, Vector3? wrapReference)
    {
        int scale = 1 << chunk.LodLevel;
        int halfSize = 8 * scale;
        
        Vector3 center = GetChunkCenter(chunk, halfSize, wrapReference);
        
        return IsOnOrForwardPlane(in NearFace, center, scale) &&
               IsOnOrForwardPlane(in LeftFace, center, scale) &&
               IsOnOrForwardPlane(in RightFace, center, scale) &&
               IsOnOrForwardPlane(in FarFace, center, scale) &&
               IsOnOrForwardPlane(in BottomFace, center, scale) &&
               IsOnOrForwardPlane(in TopFace, center, scale);
    }

    /// <summary>Tests a world-space axis-aligned box; false only when it lies completely outside one plane.</summary>
    public readonly bool IntersectsBox(Vector3 center, Vector3 halfExtents)
    {
        return Reaches(in NearFace, center, halfExtents) && Reaches(in LeftFace, center, halfExtents) &&
               Reaches(in RightFace, center, halfExtents) && Reaches(in FarFace, center, halfExtents) &&
               Reaches(in BottomFace, center, halfExtents) && Reaches(in TopFace, center, halfExtents);

        static bool Reaches(in Plane plane, Vector3 center, Vector3 halfExtents) =>
            plane.GetDistanceToPoint(center) >= -Vector3.Dot(plane.AbsNormal, halfExtents);
    }

    /// <summary>Tests a world-space sphere; false only when it lies completely outside one plane.</summary>
    public readonly bool IntersectsSphere(Vector3 center, float radius) =>
        NearFace.GetDistanceToPoint(center) >= -radius && LeftFace.GetDistanceToPoint(center) >= -radius &&
        RightFace.GetDistanceToPoint(center) >= -radius && FarFace.GetDistanceToPoint(center) >= -radius &&
        BottomFace.GetDistanceToPoint(center) >= -radius && TopFace.GetDistanceToPoint(center) >= -radius;

    /// <summary>The six planes (normal, distance) relative to <paramref name="origin"/>, for culling on the GPU.</summary>
    internal readonly void RelativeTo(Vector3 origin, Span<Vector4> planes)
    {
        ReadOnlySpan<Plane> faces = [NearFace, LeftFace, RightFace, FarFace, BottomFace, TopFace];
        for (int i = 0; i < faces.Length; i++) planes[i] = new(faces[i].Normal, faces[i].GetDistanceToPoint(origin));
    }

    internal static Vector3 GetChunkCenter(ChunkCoord chunk, int halfSize, Vector3? wrapReference = null)
    {
        int size = 2 * halfSize;
        var center = new Vector3(halfSize + size * chunk.X, halfSize + size * chunk.Y, halfSize + size * chunk.Z);
        return wrapReference is { } reference ? WorldWrap.NearestImage(center, reference) : center;
    }
    
    /// <summary>Tests whether a box is on or in front of a plane using its projected half extents.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] 
    private static bool IsOnOrForwardPlane(in Plane plane, Vector3 center, int scale)
    {
        return plane.GetDistanceToPoint(center) >= -plane.ChunkRadius * scale;
    }
}

/// <summary>A frustum plane defined by its normal and signed distance from the origin.</summary>
public struct Plane
{
    public Vector3 Normal;
    
    /// <summary>Signed distance from the origin along the plane normal.</summary>
    public float Distance;
    
    /// <summary>Absolute normal components used to project a box's half extents.</summary>
    public Vector3 AbsNormal;

    /// <summary>Projected half extent of one 16-block chunk on this plane.</summary>
    public float ChunkRadius;

    public Plane(Vector3 normal, float distance)
    {
        Normal = normal;
        Distance = distance;
        AbsNormal = Vector3.Abs(normal);
        ChunkRadius = 8f * (AbsNormal.X + AbsNormal.Y + AbsNormal.Z);
    }
    
    /// <summary>Returns signed distance to the plane; positive values are in front of it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly float GetDistanceToPoint(Vector3 point)
    {
        return Vector3.Dot(Normal, point) + Distance;
    }
}
