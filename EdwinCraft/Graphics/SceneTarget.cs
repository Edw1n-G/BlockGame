using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// Where the world is drawn when it goes to the window: a framebuffer with a 32-bit float depth buffer and the
/// game's multisampling. The window's own depth buffer has 24 fixed-point bits; with reversed depth (see
/// <see cref="DepthConvention"/>) a float buffer keeps about the same relative precision at every distance, where
/// 24 bits left some 40 blocks at 8 km and distant shores flickered. <see cref="End"/> resolves the samples and copies
/// the picture to the window, so the window itself needs no multisampling. Main thread only.
/// </summary>
public sealed class SceneTarget : IDisposable
{
    private readonly GL _gl;
    private uint _framebuffer, _color, _depth, _resolveFramebuffer, _resolveColor;
    private (int Width, int Height, int Samples) _size;

    /// <summary>The framebuffer to draw the world into; valid after <see cref="Begin"/> returned true.</summary>
    public uint Framebuffer => _framebuffer;
    /// <summary>The driver refused the framebuffer; draw into the window instead.</summary>
    public bool Failed { get; private set; }

    public SceneTarget(GL gl) => _gl = gl;

    /// <summary>Binds the scene framebuffer at the window's size; false when it cannot be made (draw into the window).</summary>
    public bool Begin(int width, int height, int samples)
    {
        if (Failed || width <= 0 || height <= 0) return false;
        samples = Math.Clamp(samples, 0, 16);
        if (_size != (width, height, samples)) Recreate(width, height, samples);
        if (Failed) return false;
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        _gl.Viewport(0, 0, (uint)width, (uint)height);
        return true;
    }

    /// <summary>Copies the picture into the window (resolving the samples first) and binds the window again.</summary>
    public void End()
    {
        var (width, height, samples) = _size;
        _gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _framebuffer);
        if (samples > 0)
        {
            // A multisample resolve needs the same format on both sides, so it goes through a texture of our own;
            // the window's format is up to the driver.
            _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _resolveFramebuffer);
            _gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
            _gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _resolveFramebuffer);
        }
        _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
        _gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    private void Recreate(int width, int height, int samples)
    {
        DeleteTargets();
        _size = (width, height, samples);
        while (_gl.GetError() != GLEnum.NoError) { }
        _color = Renderbuffer(InternalFormat.Rgba8);
        _depth = Renderbuffer(InternalFormat.DepthComponent32f);
        _framebuffer = _gl.GenFramebuffer();
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _color);
        _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _depth);
        var status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status == GLEnum.FramebufferComplete && samples > 0)
        {
            _resolveColor = Renderbuffer(InternalFormat.Rgba8, multisample: false);
            _resolveFramebuffer = _gl.GenFramebuffer();
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _resolveFramebuffer);
            _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _resolveColor);
            status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        }
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        var error = _gl.GetError();
        if (status != GLEnum.FramebufferComplete || error != GLEnum.NoError)
        {
            Failed = true;
            Console.Error.WriteLine($"[Scene] No float depth target ({status}, {error}); drawing into the window with its own depth buffer.");
            DeleteTargets();
        }

        uint Renderbuffer(InternalFormat format, bool multisample = true)
        {
            uint buffer = _gl.GenRenderbuffer();
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, buffer);
            if (multisample && samples > 0)
                _gl.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, (uint)samples, format, (uint)width, (uint)height);
            else _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, format, (uint)width, (uint)height);
            return buffer;
        }
    }

    private void DeleteTargets()
    {
        if (_framebuffer != 0) _gl.DeleteFramebuffer(_framebuffer);
        if (_resolveFramebuffer != 0) _gl.DeleteFramebuffer(_resolveFramebuffer);
        foreach (uint buffer in (uint[])[_color, _depth, _resolveColor])
            if (buffer != 0) _gl.DeleteRenderbuffer(buffer);
        _framebuffer = _color = _depth = _resolveFramebuffer = _resolveColor = 0;
        _size = default;
    }

    public void Dispose() => DeleteTargets();
}

/// <summary>
/// Reversed depth for the world: the near plane maps to depth 1 and the far plane to 0 (clip control "zero to one",
/// cleared to 0, nearer wins with "greater"). Float depth is densest near 0, which then lies far away, where the
/// perspective divide spreads depth thinnest, so the two cancel out. The menu and the UI keep OpenGL's default.
/// </summary>
public static class DepthConvention
{
    /// <summary>
    /// Turns a projection whose depth runs from 0 (near) to w (far), as <c>Matrix4x4.CreatePerspectiveFieldOfView</c>
    /// makes them, into one from w to 0: z' = w - z. Clip x, y and w and so the frustum planes stay the same.
    /// </summary>
    public static System.Numerics.Matrix4x4 Reverse(System.Numerics.Matrix4x4 projection) =>
        projection * new System.Numerics.Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, -1, 0, 0, 0, 1, 1);

    /// <summary>Sets up reversed depth for the world; call before clearing the frame.</summary>
    public static void BeginWorld(GL gl)
    {
        gl.ClipControl(ClipControlOrigin.LowerLeft, ClipControlDepth.ZeroToOne);
        gl.ClearDepth(0);
        gl.DepthFunc(DepthFunction.Greater);
    }

    /// <summary>Restores OpenGL's default depth for everything drawn after the world.</summary>
    public static void EndWorld(GL gl)
    {
        gl.ClipControl(ClipControlOrigin.LowerLeft, ClipControlDepth.NegativeOneToOne);
        gl.ClearDepth(1);
        gl.DepthFunc(DepthFunction.Less);
    }
}
