using System.Numerics;

namespace EdwinCraft.Graphics;

/// <summary>Corner math for drawing the player's view frustum from the debug camera.</summary>
public static class FrustumOutline
{
    /// <summary>
    /// The eight corners of a perspective frustum, relative to its eye: near plane 0-3, far plane 4-7, each in the
    /// order bottom-left, bottom-right, top-right, top-left.
    /// </summary>
    public static Vector3[] Corners(Vector3 front, Vector3 up, Vector3 right, float fovYDegrees, float aspect, float near, float far)
    {
        float tan = MathF.Tan(fovYDegrees * MathF.PI / 360f);
        var corners = new Vector3[8];
        for (int plane = 0; plane < 2; plane++)
        {
            float distance = plane == 0 ? near : far;
            float h = distance * tan, w = h * aspect;
            Vector3 center = front * distance;
            corners[plane * 4 + 0] = center - right * w - up * h;
            corners[plane * 4 + 1] = center + right * w - up * h;
            corners[plane * 4 + 2] = center + right * w + up * h;
            corners[plane * 4 + 3] = center - right * w + up * h;
        }
        return corners;
    }
}
