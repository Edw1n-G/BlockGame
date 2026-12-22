using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Textures;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// Draws grass blades on the grass blocks near the player. Blades exist only on the GPU: <see cref="GrassCollector"/>
/// lists the grass block tops in view, without those hidden behind terrain, and <c>grass.vert</c> places, shapes and
/// moves a fixed number of blades on each from hashes of the block position. Follows Acerola's grass
/// (github.com/GarrettGunnell/Grass): instanced blade geometry, culling in a compute shader, a simpler blade far away,
/// scrolling noise as wind, and a dark root to bright tip gradient instead of shadows. Graphics thread only.
/// </summary>
internal sealed class GrassRenderer : IDisposable
{
    // Must match grass.vert.
    internal const int NearBlades = 32, FarBlades = 16;
    // Corners 0 and 1 are at the root, 2 and 3 above them, 4 and 5 higher up and 6 is the tip. grass.vert lights only the
    // corners that triangles start with, so there are few of those: 3 and 5, and 0 of the far blade.
    private static readonly uint[] NearBlade = [3, 0, 1, 3, 2, 0, 3, 5, 2, 5, 4, 2, 5, 6, 4], FarBlade = [0, 1, 2];
    /// <summary>Distance in blocks where the simple blade takes over.</summary>
    internal const float NearRadius = 20;
    // The tallest blade leaning at full wind stays within this of the block top's center.
    private const float Margin = 1.6f;

    private readonly Gpu _gpu;
    private readonly GrassCollector _collector;
    private readonly Shader _shader;
    private readonly int _grassLayer;
    private readonly GpuBuffer _indices;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    internal GrassRenderer(Gpu gpu, ChunkMeshFactory meshes, int grassLayer)
    {
        _gpu = gpu;
        _grassLayer = grassLayer;
        _collector = new(gpu, meshes);
        _shader = new Shader(gpu, Shader.PathOf("grass.vert"), Shader.PathOf("grass.frag"));
        _indices = GpuBuffer.From<uint>(gpu, Indices());
    }

    /// <summary>The triangles of one block's near blades, then those of its far ones.</summary>
    internal static uint[] Indices() =>
    [
        .. Enumerable.Range(0, NearBlades).SelectMany(blade => NearBlade.Select(corner => (uint)blade * 7 + corner)),
        .. Enumerable.Range(0, FarBlades).SelectMany(blade => FarBlade.Select(corner => (uint)blade * 3 + corner))
    ];

    /// <summary>
    /// Culls for and draws around <paramref name="camera"/> (the player's, also while the debug camera is on);
    /// <paramref name="terrain"/> supplies the view and fog of this frame.
    /// </summary>
    internal void Draw(ChunkProvider provider, in Frustum frustum, Vector3 camera, ShaderManager terrain, SceneLight sceneLight, TextureArray texture,
        float radius, int viewportHeight, float rain, ObjectOcclusion? occlusion)
    {
        if (!_collector.Collect(provider, frustum, camera, _grassLayer, radius, NearRadius, Margin,
            (uint)(NearBlades * NearBlade.Length), (uint)(FarBlades * FarBlade.Length), occlusion)) return;
        _shader.SetUniform("uView", terrain.View);
        _shader.SetUniform("uProjection", terrain.Projection);
        var origin = terrain.Origin;
        _shader.SetUniform("uCameraBlock", origin.X, origin.Y, origin.Z);
        _shader.SetUniform("uCameraFraction", origin.Fraction);
        _shader.SetUniform("uCullingCamera", camera - origin.Position);
        _shader.SetUniform("uWrapPeriod", (float)WorldWrap.PeriodBlocks);
        _shader.SetUniform("uRadius", radius);
        _shader.SetUniform("uNearRadius", NearRadius);
        _shader.SetUniform("uViewportHeight", (float)viewportHeight);
        // Wrapped hourly like the texture animations, so the float keeps its precision.
        _shader.SetUniform("uTime", (float)(_clock.Elapsed.TotalSeconds % 3600));
        _shader.SetUniform("uWind", 1 + 0.8f * Math.Clamp(rain, 0, 1));
        _shader.SetUniform("uGrassLayer", (float)_grassLayer);
        sceneLight.SetOn(_shader);
        _shader.SetUniform("uFogColor", terrain.FogColor);
        _shader.SetUniform("uFogStart", terrain.FogEnd * ShaderManager.FogStartFraction);
        _shader.SetUniform("uFogEnd", terrain.FogEnd);
        _shader.SetTexture("uTexture", texture.Texture);
        _shader.SetBuffer(2, _collector.Blocks);
        // Blades are flat and seen from both sides.
        _shader.SetUniform("uDetailed", true);
        _gpu.DrawIndexedIndirect(_shader, DrawState.TwoSided, null, _indices, _collector.DrawArguments);
        if (radius <= NearRadius) return;
        _shader.SetUniform("uDetailed", false);
        _gpu.DrawIndexedIndirect(_shader, DrawState.TwoSided, null, _indices, _collector.FarDraw);
    }

    public void Dispose()
    {
        _collector.Dispose();
        _indices.Dispose();
        _shader.Dispose();
    }
}
