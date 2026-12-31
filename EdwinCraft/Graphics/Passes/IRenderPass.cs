using System.Numerics;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Textures;

namespace EdwinCraft.Graphics.Passes;

/// <summary>
/// One visual effect drawn after the terrain (rain, particles, fireflies, characters, ...). A feature adds its pass to
/// the <see cref="Renderer"/> (<see cref="Renderer.AddPass"/>) and owns what it draws; the terrain renderer needs no
/// edit. Passes draw in <see cref="Order"/>, lowest first; the renderer disposes them.
/// </summary>
public interface IRenderPass : IDisposable
{
    /// <summary>Draw order after the terrain: transparent effects first, then characters, then overlays.</summary>
    int Order { get; }

    void Draw(in FrameContext frame);
}

/// <summary>Well-known pass orders, with gaps for new passes.</summary>
public static class PassOrder
{
    public const int Lightning = 50;
    public const int Rain = 100;
    public const int Doors = 80;
    public const int Fish = 150;
    public const int Particles = 200;
    public const int Birds = 250;
    public const int Fireflies = 300;
    public const int Characters = 400;
    public const int CarriedBlocks = 410;
    /// <summary>See-through, so after everything solid that they can hide.</summary>
    public const int Clouds = 500;
    public const int Hand = 900;
}

/// <summary>
/// What every pass needs about the frame being drawn: the view's camera, fog and light. <c>ViewerPosition</c> is the
/// viewing camera (the debug camera while it is on); <c>ViewportHeight</c> is the scene height in pixels (smaller
/// than the window with a render scale below 100), <c>FramebufferHeight</c> the window's.
/// <c>CullingFrustum</c> (absolute world coordinates) and <c>CullingPosition</c> belong to the player's camera also while the debug camera is on: passes cull with these, never
/// with View and Projection, so the debug camera shows what the player's view keeps. In a wrap-around world test the copy
/// nearest <c>CullingPosition</c>. <c>Occlusion</c> hides what lies behind the terrain; it is null when the frame has no
/// occlusion culling, and set only while the viewer is the culling camera. <c>BlockModels</c> are the quads of all blocks that
/// are 3D models, for binding 4 of a shader with <c>block_model.glsl</c>.
/// </summary>
public readonly record struct FrameContext(
    Matrix4x4 View,
    Matrix4x4 Projection,
    CameraOrigin Origin,
    Vector3 ViewerPosition,
    SceneLight Light,
    Vector3 FogColor,
    float FogStart,
    float FogEnd,
    int ViewportHeight,
    int FramebufferHeight,
    bool CameraInWater,
    TextureArray TerrainTexture,
    Frustum CullingFrustum,
    Vector3 CullingPosition,
    ObjectOcclusion? Occlusion,
    GpuBuffer BlockModels)
{
    /// <summary>For passes without shadows and lanterns.</summary>
    public float Daylight => Light.Daylight;
}
