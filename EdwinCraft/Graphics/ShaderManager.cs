using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Textures;
using EdwinCraft.Window;
using System.Numerics;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Configures terrain shaders, view/projection uniforms, and texture binding.</summary>
public class ShaderManager : IDisposable
{
    
    private readonly Shader _shader;
    private GL _gl; 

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
    /// <summary>Terrain light multiplier from the day cycle; 1 is full daylight.</summary>
    public float Daylight { get; set; } = 1;
    /// <summary>Lights in players' hands: world position and brightness in [0, 1]; see <see cref="Graphics.CarriedLights"/>.</summary>
    public Vector4[] CarriedLights { get; set; } = Graphics.CarriedLights.None;
    /// <summary><see cref="CarriedLights"/> relative to the viewing camera of the last <see cref="Use"/> call, as the shaders take it.</summary>
    public Vector4[] RelativeCarriedLights { get; } = new Vector4[Graphics.CarriedLights.Max];
    /// <summary>Vertical field of view in degrees, used for both the player and debug cameras.</summary>
    public float FieldOfView { get; set; } = 45f;
    /// <summary>Texture layer drawn see-through (water) by a program built with FLUID_DITHER; -1 for none.</summary>
    public float FluidLayer { get; set; } = -1;
    /// <summary>Texture layers tinted by region (grass tops and leaves); -1 for none.</summary>
    public float GrassLayer { get; set; } = -1;
    public float LeavesLayer { get; set; } = -1;
    /// <summary>PS1-style vertex snapping: vertices snap to a grid of this many cells per half screen (x, y); zero turns it off.</summary>
    public Vector2 SnapGrid { get; set; }
    /// <summary>Debug view: tint terrain by LOD level (see shader.frag).</summary>
    public bool LodColors { get; set; }
    /// <summary>Most animated texture layers the terrain shader handles (matches MAX_ANIMATIONS in shader.frag).</summary>
    public const int MaxTextureAnimations = 8;
    /// <summary>Animated texture layers: (layer, scroll u, scroll v, wobble), at most <see cref="MaxTextureAnimations"/>.</summary>
    public System.Numerics.Vector4[] TextureAnimations { get; set; } = [];
    /// <summary>Seconds on the texture animation clock.</summary>
    public float AnimationTime { get; set; }
    /// <summary>Fraction of <see cref="FogEnd"/> where fog begins.</summary>
    public const float FogStartFraction = 0.6f;
    
    public ShaderManager(GL gl, string vertexShaderFile, string fragmentShaderFile, IReadOnlyList<string>? defines = null)
    {
        _gl = gl;

        string vertPath = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", vertexShaderFile);
        string fragPath = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", fragmentShaderFile);
        
        _shader = new Shader(gl, vertPath, fragPath, defines);
    }
    
    /// <summary>
    /// Applies rendering state and camera uniforms, returning the camera's culling frustum. A <paramref name="viewCamera"/>
    /// (the F1 debug camera) changes only what is shown: culling and the wrap centre stay on <paramref name="camera"/>.
    /// </summary>
    public unsafe Frustum Use(GL gl, Camera camera, Camera? viewCamera = null)
    {
        gl.Enable(EnableCap.DepthTest);
        gl.Enable(EnableCap.CullFace);
        
        gl.CullFace(GLEnum.Back);
        gl.FrontFace(FrontFaceDirection.Ccw);
        
        _shader.Use();
        
        var size = WindowSetup.Window.FramebufferSize;
        camera.AspectRatio = (float)size.X / size.Y; 
        
        // The frustum culls absolute chunk coordinates, so it keeps the absolute view; drawing uses the relative one.
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(FieldOfView), camera.AspectRatio, camera.nearPlane, camera.farPlane);
        Frustum frustum = camera.CreateFrustum(camera.GetViewMatrix(), projection);
        var view = camera.GetRelativeViewMatrix();
        
        if (viewCamera != null)
        {
            viewCamera.AspectRatio = (float)size.X / size.Y;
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

        _shader.SetUniform("uTexture", 0);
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
        _shader.SetUniform("uDaylight", Daylight);
        for (int i = 0; i < RelativeCarriedLights.Length; i++)
            RelativeCarriedLights[i] = new Vector4(Origin.Relative(CarriedLights[i].AsVector3()), CarriedLights[i].W);
        Graphics.CarriedLights.SetOn(_shader, RelativeCarriedLights);
        if (FluidLayer >= 0) _shader.SetUniform("uFluidLayer", FluidLayer);
        _shader.SetUniform("uGrassLayer", GrassLayer);
        _shader.SetUniform("uLeavesLayer", LeavesLayer);
        _shader.SetUniform("uSnapGrid", SnapGrid);
        _shader.SetUniform("uLodColors", LodColors ? 1 : 0);
        _shader.SetUniform("uAnimCount", TextureAnimations.Length);
        if (TextureAnimations.Length > 0)
        {
            _shader.SetUniform("uAnim", TextureAnimations.AsSpan());
            _shader.SetUniform("uTime", AnimationTime);
        }

        return frustum;
    }
    
    /// <summary>Makes the program current again after another one ran; keeps the uniforms of the last <see cref="Use"/>.</summary>
    public void Bind() => _shader.Use();

    /// <summary>Binds the terrain texture array to texture slot zero.</summary>
    public void BindTexture(TextureArray texture)
    {
        texture.Bind(TextureUnit.Texture0);
    }

    public void Dispose()
    {
        _shader.Dispose();
    }
}
