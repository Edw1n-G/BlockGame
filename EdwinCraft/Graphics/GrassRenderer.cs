using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Textures;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// Draws grass blades on the grass blocks near the player. Blades exist only on the GPU: <see cref="GrassCollector"/>
/// lists the grass block tops in view, without those hidden behind terrain, and <c>grass.vert</c> places, shapes and
/// moves a fixed number of blades on each from hashes of the block position. Follows Acerola's grass
/// (github.com/GarrettGunnell/Grass): instanced blade geometry, culling in a compute shader, a simpler blade far away,
/// scrolling noise as wind, and a dark root to bright tip gradient instead of shadows. Graphics thread only.
/// </summary>
internal sealed unsafe class GrassRenderer : IDisposable
{
    // Must match grass.vert: the near blade has two quads and a tip (5 triangles), the far blade is one triangle.
    internal const int NearBlades = 32, FarBlades = 16, NearBladeVertices = 15, FarBladeVertices = 3;
    /// <summary>Distance in blocks where the simple blade takes over.</summary>
    internal const float NearRadius = 20;
    // The tallest blade leaning at full wind stays within this of the block top's center.
    private const float Margin = 1.6f;

    private readonly GL _gl;
    private readonly GrassCollector _collector;
    private readonly Shader _shader;
    private readonly uint _vao;
    private readonly int _grassLayer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    internal GrassRenderer(GL gl, GlChunkMeshFactory meshes, int grassLayer)
    {
        _gl = gl;
        _grassLayer = grassLayer;
        _collector = new(gl, meshes);
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "grass.vert"), Path.Combine(dir, "grass.frag"));
        _vao = gl.GenVertexArray();
    }

    /// <summary>
    /// Culls for and draws around <paramref name="camera"/> (the player's, also while the debug camera is on);
    /// <paramref name="terrain"/> supplies the view, fog and light of this frame.
    /// </summary>
    internal void Draw(ChunkProvider provider, in Frustum frustum, Vector3 camera, ShaderManager terrain, TextureArray texture,
        float radius, int viewportHeight, float rain, ObjectOcclusion? occlusion)
    {
        if (!_collector.Collect(provider, frustum, camera, _grassLayer, radius, NearRadius, Margin,
            NearBlades * NearBladeVertices, FarBlades * FarBladeVertices, occlusion)) return;
        _shader.Use();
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
        _shader.SetUniform("uTexture", 0);
        _shader.SetUniform("uGrassLayer", (float)_grassLayer);
        _shader.SetUniform("uDaylight", terrain.Daylight);
        _shader.SetUniform("uCarriedLight", terrain.RelativeCarriedLight);
        _shader.SetUniform("uFogColor", terrain.FogColor);
        _shader.SetUniform("uFogStart", terrain.FogEnd * ShaderManager.FogStartFraction);
        _shader.SetUniform("uFogEnd", terrain.FogEnd);
        texture.Bind(TextureUnit.Texture0);
        bool cull = _gl.IsEnabled(EnableCap.CullFace);
        _gl.Disable(EnableCap.CullFace); // Blades are flat and seen from both sides.
        _gl.BindVertexArray(_vao);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 2, _collector.Blocks);
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _collector.DrawArguments);
        _shader.SetUniform("uDetailed", true);
        _gl.DrawArraysIndirect(PrimitiveType.Triangles, (void*)0);
        if (radius > NearRadius)
        {
            _shader.SetUniform("uDetailed", false);
            _gl.DrawArraysIndirect(PrimitiveType.Triangles, (void*)16);
        }
        _gl.BindVertexArray(0);
        if (cull) _gl.Enable(EnableCap.CullFace);
    }

    public void Dispose()
    {
        _collector.Dispose();
        _shader.Dispose();
        _gl.DeleteVertexArray(_vao);
    }
}
