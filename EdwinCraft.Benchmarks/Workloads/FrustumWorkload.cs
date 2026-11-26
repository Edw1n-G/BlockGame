using EdwinCraft.Core.Common;
using EdwinCraft.Graphics;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using System.Numerics;
using System.Security.Cryptography;

namespace EdwinCraft.Benchmarks.Workloads;

/// <summary>Renderer-style frustum scan over a fully resident high-distance selection.</summary>
public sealed class FrustumWorkload
{
    private readonly ChunkCoord[] _coords;
    private readonly Frustum _frustum;
    public int Count => _coords.Length;

    public static int Distance(string scenario) => scenario switch
    {
        "distance-20" => 20,
        "distance-32" => 32,
        _ => throw new ArgumentException($"Unknown frustum scenario: {scenario}")
    };

    public FrustumWorkload(string scenario)
    {
        int distance = Distance(scenario);
        var camera = new Camera(new Vector3(0, 150, 0)) { AspectRatio = 4f / 3f };
        camera.Rotate(0, 45);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, camera.AspectRatio, camera.nearPlane, camera.farPlane);
        _frustum = camera.CreateFrustum(camera.GetViewMatrix(), projection);
        _coords = WorkloadCatalog.Select(camera.GetChunkCoord(camera.Position), distance, distance)
            .OrderBy(c => c.X).ThenBy(c => c.Y).ThenBy(c => c.Z).ToArray();
    }

    public int CountVisible()
    {
        int visible = 0;
        foreach (var coord in _coords)
            if (_frustum.IsInFrustum(coord)) visible++;
        return visible;
    }

    /// <summary>Independent positive-corner AABB check for workload validation.</summary>
    public int CountVisibleReference()
    {
        int visible = 0;
        var planes = new[] { _frustum.NearFace, _frustum.LeftFace, _frustum.RightFace,
            _frustum.FarFace, _frustum.BottomFace, _frustum.TopFace };
        foreach (var coord in _coords)
        {
            bool inside = true;
            foreach (var plane in planes)
            {
                Vector3 normal = plane.Normal;
                float px = 16f * coord.X + (normal.X >= 0 ? 16f : 0f);
                float py = 16f * coord.Y + (normal.Y >= 0 ? 16f : 0f);
                float pz = 16f * coord.Z + (normal.Z >= 0 ? 16f : 0f);
                if (normal.X * px + normal.Y * py + normal.Z * pz + plane.Distance < 0)
                {
                    inside = false;
                    break;
                }
            }
            if (inside) visible++;
        }
        return visible;
    }

    public string Fingerprint()
    {
        using var stream = new MemoryStream();
        foreach (var coord in _coords)
        {
            stream.Write(BitConverter.GetBytes(coord.X));
            stream.Write(BitConverter.GetBytes(coord.Y));
            stream.Write(BitConverter.GetBytes(coord.Z));
            stream.WriteByte(coord.LodLevel);
        }
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }
}
