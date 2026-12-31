using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Blocks;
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
/// scrolling noise as wind, and a dark root to bright tip gradient instead of shadows. Blades are square and stand on the
/// texels of the blocks; how high and thick is told by <c>meadow.glsl</c>, which also colours the ground. Graphics thread only.
/// </summary>
internal sealed class GrassRenderer : IDisposable
{
    // Must match grass.vert.
    internal const int NearBlades = 72, FarBlades = 24;
    // Corners 0 and 1 are at the root, 2 and 3 above them, 4 and 5 above those, and 6 is the tip of a near blade. A far one
    // ends with 2 and 3. grass.vert lights only the corner that all triangles of a blade start with: 2.
    internal const int NearCorners = 7, FarCorners = 4;
    private static readonly uint[] NearBlade = [2, 0, 1, 2, 1, 3, 2, 3, 5, 2, 5, 6, 2, 6, 4], FarBlade = [2, 0, 1, 2, 1, 3];
    /// <summary>Distance in blocks where the simple blade takes over.</summary>
    internal const float NearRadius = 20;
    // The tallest blade leaning at full wind stays within this of the block top's center.
    private const float Margin = 2.4f;

    private readonly Gpu _gpu;
    private readonly GrassCollector _collector;
    private readonly Shader _shader;
    private readonly Vector4[] _grass, _looks;
    private readonly GpuBuffer _indices;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    internal GrassRenderer(Gpu gpu, ChunkMeshFactory meshes, Vector4[] grass, Vector4[] looks)
    {
        _gpu = gpu;
        (_grass, _looks) = (grass, looks);
        _collector = new(gpu, meshes);
        _shader = new Shader(gpu, Shader.PathOf("grass.vert"), Shader.PathOf("grass.frag"));
        _indices = GpuBuffer.From<uint>(gpu, Indices());
    }

    /// <summary>Most tops with blades, as in meadow.glsl.</summary>
    internal const int MostTops = 8;

    /// <summary>What meadow.glsl wants to know of the tops with blades; places without one have the layer -1.</summary>
    internal static Vector4[] Tops(IReadOnlyList<BlockRegistry.GrassTop> tops) => [.. Enumerable.Range(0, MostTops)
        .Select(i => i < tops.Count ? new Vector4(tops[i].Layer, tops[i].Low, tops[i].High, tops[i].Tinted ? 1 : 0) : new Vector4(-1, 0, 0, 0))];

    private const int VectorsPerLook = 6;

    /// <summary>How the blades on each of the tops look, as in meadow.glsl.</summary>
    internal static Vector4[] Looks(IReadOnlyList<BlockRegistry.GrassTop> tops)
    {
        var looks = new Vector4[MostTops * VectorsPerLook];
        for (int i = 0; i < Math.Min(tops.Count, MostTops); i++)
        {
            var style = tops[i].Style;
            var look = looks.AsSpan(i * VectorsPerLook, VectorsPerLook);
            look[0] = new(style.Lean, style.Width, style.Clumps, 0);
            look[1] = new(style.Tip, style.Plumes);
            look[2] = new(style.PlumeColor, style.Flowers);
            for (int c = 0; c < BladeStyle.MostFlowerColors; c++) look[3 + c] = new(style.FlowerColors[c % style.FlowerColors.Count], 0);
        }
        return looks;
    }

    /// <summary>The triangles of one block's near blades, then those of its far ones.</summary>
    internal static uint[] Indices() =>
    [
        .. Enumerable.Range(0, NearBlades).SelectMany(blade => NearBlade.Select(corner => (uint)blade * NearCorners + corner)),
        .. Enumerable.Range(0, FarBlades).SelectMany(blade => FarBlade.Select(corner => (uint)blade * FarCorners + corner))
    ];

    /// <summary>How strong the wind is while it rains this much (0 to 1), for all plants.</summary>
    internal static float WindFor(float rain) => 1 + 0.8f * Math.Clamp(rain, 0, 1);

    /// <summary>
    /// Culls for and draws around <paramref name="camera"/> (the player's, also while the debug camera is on);
    /// <paramref name="terrain"/> supplies the view and fog of this frame.
    /// </summary>
    internal void Draw(ChunkProvider provider, in Frustum frustum, Vector3 camera, ShaderManager terrain, SceneLight sceneLight, TextureArray texture,
        float radius, int viewportHeight, float rain, ObjectOcclusion? occlusion)
    {
        if (!_collector.Collect(provider, frustum, camera, _grass, radius, NearRadius, Margin,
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
        _shader.SetUniform("uWind", WindFor(rain));
        _shader.SetUniform("uGrass", _grass);
        _shader.SetUniform("uBlades", _looks);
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
