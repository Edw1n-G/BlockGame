using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Textures;
using System.Numerics;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>Configures terrain shaders, view/projection uniforms, and texture binding.</summary>
public class ShaderManager : IDisposable
{
    private readonly Gpu _gpu;
    private readonly Shader _shader;

    /// <summary>
    /// Camera-relative view (camera at the origin) and projection used by the last <see cref="Use"/> call, for overlays
    /// drawn in the same frame. Overlays pass positions through <see cref="Origin"/>.<see cref="CameraOrigin.Relative(Vector3)"/>.
    /// </summary>
    public Matrix4x4 View { get; private set; }
    /// <summary>The viewing camera's position from the last <see cref="Use"/> call.</summary>
    public CameraOrigin Origin { get; private set; }
    public Matrix4x4 Projection { get; private set; }

    /// <summary>Horizontal distance in blocks where fog is opaque; 0 disables fog.</summary>
    public float FogEnd { get; set; }
    /// <summary>Fog color; matches the sky clear color.</summary>
    public Vector3 FogColor { get; set; } = new(100f / 255f, 149f / 255f, 237f / 255f);
    /// <summary>Vertical field of view in degrees, used for both the player and debug cameras.</summary>
    public float FieldOfView { get; set; } = 45f;
    /// <summary>Texture layer of water, which flows and is drawn see-through by a program built with FLUID_DITHER; -1 for none.</summary>
    public float FluidLayer { get; set; } = -1;
    /// <summary>Tops with blades of grass as meadow.glsl wants them: layer, lowest and highest blades, 1 if tinted by region.</summary>
    public System.Numerics.Vector4[] Grass { get; set; } = GrassRenderer.Tops([]);
    /// <summary>How those blades look, see <see cref="GrassRenderer.Looks"/>.</summary>
    public System.Numerics.Vector4[] Blades { get; set; } = GrassRenderer.Looks([]);
    /// <summary>How far blades stand on the grass, in blocks; 0 without any. The ground between them is darker.</summary>
    public float GrassRadius { get; set; }
    /// <summary>Texture layer of leaves, tinted by region; -1 for none.</summary>
    public float LeavesLayer { get; set; } = -1;
    /// <summary>Debug view: tint terrain by LOD level (see shader.frag).</summary>
    public bool LodColors { get; set; }
    /// <summary>Most animated texture layers the terrain shader handles (matches MAX_ANIMATIONS in shader.frag).</summary>
    public const int MaxTextureAnimations = 8;
    /// <summary>Animated texture layers: (layer, scroll u, scroll v, wobble), at most <see cref="MaxTextureAnimations"/>.</summary>
    public System.Numerics.Vector4[] TextureAnimations { get; set; } = [];
    /// <summary>How strongly plants that are block models sway: 1 in dry weather.</summary>
    public float Wind { get; set; } = 1;
    /// <summary>Seconds on the clock of texture animations and wind.</summary>
    public float AnimationTime { get; set; }
    /// <summary>Fraction of <see cref="FogEnd"/> where fog begins.</summary>
    public const float FogStartFraction = 0.6f;
    
    public ShaderManager(Gpu gpu, string vertexShaderFile, string fragmentShaderFile, IReadOnlyList<string>? defines = null)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf(vertexShaderFile), Shader.PathOf(fragmentShaderFile), defines);
    }
    
    /// <summary>
    /// Sets all uniforms but the light (<see cref="SceneLight.SetOn"/>), returning the camera's culling frustum. A <paramref name="viewCamera"/>
    /// (the F1 debug camera) changes only what is shown: culling and the wrap centre stay on <paramref name="camera"/>.
    /// </summary>
    public Frustum Use(Camera camera, Camera? viewCamera = null)
    {
        camera.AspectRatio = (float)_gpu.Screen.Width / _gpu.Screen.Height;
        
        // The frustum culls absolute chunk coordinates, so it keeps the absolute view; drawing uses the relative one.
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(FieldOfView), camera.AspectRatio, camera.nearPlane, camera.farPlane);
        Frustum frustum = camera.CreateFrustum(camera.GetViewMatrix(), projection);
        var view = camera.GetRelativeViewMatrix();
        
        if (viewCamera != null)
        {
            viewCamera.AspectRatio = camera.AspectRatio;
            var debugView = viewCamera.GetRelativeViewMatrix();
            var debugProjection = DepthConvention.Reverse(Matrix4x4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(FieldOfView), viewCamera.AspectRatio, viewCamera.nearPlane, viewCamera.farPlane));
            _shader.SetUniform("uView", debugView);
            _shader.SetUniform("uProjection", debugProjection);
            View = debugView; Projection = debugProjection;
        }
        else
        {
            // Drawn with reversed depth (see DepthConvention); the frustum planes are the same either way.
            var drawProjection = DepthConvention.Reverse(projection);
            _shader.SetUniform("uView", view);
            _shader.SetUniform("uProjection", drawProjection);
            View = view; Projection = drawProjection;
        }

        // Fog follows the viewing camera so the debug camera can inspect the streaming edge.
        var viewer = viewCamera ?? camera;
        Origin = CameraOrigin.From(viewer.Position);
        _shader.SetUniform("uCameraBlock", Origin.X, Origin.Y, Origin.Z);
        _shader.SetUniform("uCameraFraction", Origin.Fraction);
        // Wrap-around world: chunks are drawn at their copy nearest the player (see WorldWrap).
        _shader.SetUniform("uWrapPeriod", (float)EdwinCraft.Core.Common.WorldWrap.PeriodBlocks);
        _shader.SetUniform("uWrapCenter", new System.Numerics.Vector2(camera.Position.X, camera.Position.Z));
        _shader.SetUniform("uFogColor", FogColor);
        _shader.SetUniform("uFogStart", FogEnd * FogStartFraction);
        _shader.SetUniform("uFogEnd", FogEnd);
        _shader.SetUniform("uFluidLayer", FluidLayer);
        _shader.SetUniform("uGrass", Grass);
        _shader.SetUniform("uBlades", Blades);
        _shader.SetUniform("uGrassRadius", GrassRadius);
        _shader.SetUniform("uLeavesLayer", LeavesLayer);
        _shader.SetUniform("uLodColors", LodColors ? 1 : 0);
        _shader.SetUniform("uAnimCount", TextureAnimations.Length);
        if (TextureAnimations.Length > 0) _shader.SetUniform("uAnim", TextureAnimations.AsSpan());
        _shader.SetUniform("uTime", AnimationTime);
        _shader.SetUniform("uWind", Wind);

        return frustum;
    }
    
    /// <summary>The terrain program, with the uniforms of the last <see cref="Use"/>.</summary>
    public Shader Shader => _shader;

    public void BindTexture(TextureArray texture) => _shader.SetTexture("uTexture", texture.Texture);

    public void Dispose()
    {
        _shader.Dispose();
    }
}
