using EdwinCraft.Core.Player;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics;
using System.Numerics;
using Plane = EdwinCraft.Graphics.Plane;

namespace EdwinCraft.Player;

public class Camera(Vector3 position)
{
    /// <summary>A free-flying camera with view matrices, rotation, and chunk-coordinate conversion.</summary>
    public Vector3 Position { get; set; } = position;
    public Vector3 Front { get; set; } = -Vector3.UnitZ;
    public Vector3 GlobalUp { get; set; } = Vector3.UnitY;
    public Vector3 Right => Vector3.Normalize(Vector3.Cross(Front, GlobalUp));
    public Vector3 Up => Vector3.Normalize(Vector3.Cross(Right, Front));
    
    /// <summary>Yaw in degrees around the Y axis.</summary>
    public float Yaw { get; set; } = -90f; 
    /// <summary>Pitch in degrees around the X axis.</summary>
    public float Pitch { get; set; } = 0f;
    
    public float nearPlane = 0.1f;
    public float farPlane = 1500f;
    /// <summary>Vertical field of view in degrees.</summary>
    public float fovY = 45f;
    public float AspectRatio = 16f / 9f;
    
    /// <summary>Returns the containing LOD 0 chunk, including for negative world coordinates.</summary>
    public ChunkCoord GetChunkCoord(Vector3 pos)
    {
        int cx = (int)MathF.Floor(pos.X / 16f);
        int cy = (int)MathF.Floor(pos.Y / 16f);
        int cz = (int)MathF.Floor(pos.Z / 16f);
        return new ChunkCoord(cx, cy, cz, 0);// Camera coordinates always use LOD 0.
    }
    
    public Matrix4x4 GetViewMatrix()
    {
        return Matrix4x4.CreateLookAt(Position, Position + Front, GlobalUp);
    }

    /// <summary>The view matrix with the camera at the origin, for camera-relative rendering (see <see cref="CameraOrigin"/>).</summary>
    public Matrix4x4 GetRelativeViewMatrix()
    {
        return Matrix4x4.CreateLookAt(Vector3.Zero, Front, GlobalUp);
    }
    
    /// <summary>Applies yaw/pitch deltas in degrees, clamping pitch to -89..89 to avoid flipping.</summary>
    public void Rotate(float deltayaw, float deltapitch)
    {
        Yaw += deltayaw;
        Pitch -= deltapitch;
        Pitch = Math.Clamp(Pitch, -89.0f, 89.0f);
        
        Vector3 front;
        front.X = MathF.Cos(MathHelper.DegreesToRadians(Yaw)) * MathF.Cos(MathHelper.DegreesToRadians(Pitch));
        front.Y = MathF.Sin(MathHelper.DegreesToRadians(Pitch));
        front.Z = MathF.Sin(MathHelper.DegreesToRadians(Yaw)) * MathF.Cos(MathHelper.DegreesToRadians(Pitch));
        
        Front = Vector3.Normalize(front);
    }
    
    public Frustum CreateFrustum(Matrix4x4 view, Matrix4x4 projection)
    {
        Matrix4x4 vp = view * projection;
        Frustum frustum = new Frustum();
    
        // Left Face (w + x)
        frustum.LeftFace = NormalizePlane(new Plane(
            new Vector3(vp.M14 + vp.M11, vp.M24 + vp.M21, vp.M34 + vp.M31), vp.M44 + vp.M41));

        // Right Face (w - x)
        frustum.RightFace = NormalizePlane(new Plane(
            new Vector3(vp.M14 - vp.M11, vp.M24 - vp.M21, vp.M34 - vp.M31), vp.M44 - vp.M41));

        // Bottom Face (w + y)
        frustum.BottomFace = NormalizePlane(new Plane(
            new Vector3(vp.M14 + vp.M12, vp.M24 + vp.M22, vp.M34 + vp.M32), vp.M44 + vp.M42));

        // Top Face (w - y)
        frustum.TopFace = NormalizePlane(new Plane(
            new Vector3(vp.M14 - vp.M12, vp.M24 - vp.M22, vp.M34 - vp.M32), vp.M44 - vp.M42));

        // Near Face (w + z)
        frustum.NearFace = NormalizePlane(new Plane(
            new Vector3(vp.M13, vp.M23, vp.M33), vp.M43));

        // Far Face (w - z)
        frustum.FarFace = NormalizePlane(new Plane(
            new Vector3(vp.M14 - vp.M13, vp.M24 - vp.M23, vp.M34 - vp.M33), vp.M44 - vp.M43));

        return frustum;
    }

    private Plane NormalizePlane(Plane p)
    {
        float length = p.Normal.Length();
        // Avoid division by zero for a degenerate plane.
        if (length <= 0) return p; 
    
        return new Plane(p.Normal / length, p.Distance / length);
    }
}