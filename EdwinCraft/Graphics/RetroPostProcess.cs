using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// PS1-style look: the world is drawn into a low-resolution framebuffer (240 lines, like most PS1 games),
/// then scaled up with nearest sampling and reduced to 15-bit color with a 4x4 ordered dither.
/// The UI is drawn afterwards at full resolution so text stays readable. Main thread only.
/// </summary>
public sealed class RetroPostProcess : IDisposable
{
    /// <summary>Scene height in pixels; the width follows the window's aspect ratio.</summary>
    public const int SceneHeight = 240;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao;
    private uint _framebuffer, _color, _depth;
    private (int Width, int Height) _size;

    /// <summary>The low-resolution scene target, valid after <see cref="Begin"/>.</summary>
    public uint Framebuffer => _framebuffer;

    public RetroPostProcess(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "retro.vert"), Path.Combine(dir, "retro.frag"));
        // Core profile requires a bound VAO even though vertices come from gl_VertexID.
        _vao = gl.GenVertexArray();
    }

    /// <summary>Low-resolution scene size for a window: <see cref="SceneHeight"/> lines (never more than the window), same aspect.</summary>
    /// <summary>Terrain vertices snap to whole pixels of the low-resolution scene, like the PS1 without sub-pixel precision.</summary>
    public const float SnapPixels = 1f;

    /// <summary>The vertex snap grid (cells per half screen) for a scene size.</summary>
    public static System.Numerics.Vector2 SnapGrid((int Width, int Height) scene) =>
        new System.Numerics.Vector2(scene.Width, scene.Height) * 0.5f / SnapPixels;

    public static (int Width, int Height) SceneSize(int windowWidth, int windowHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0) return (1, 1);
        int height = Math.Min(SceneHeight, windowHeight);
        int width = Math.Max(1, (int)MathF.Round(windowWidth * (float)height / windowHeight));
        return (width, height);
    }

    /// <summary>Redirects drawing into the low-resolution framebuffer; call before clearing the frame.</summary>
    public void Begin(int windowWidth, int windowHeight)
    {
        var size = SceneSize(windowWidth, windowHeight);
        if (size != _size) Recreate(size);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        _gl.Viewport(0, 0, (uint)size.Width, (uint)size.Height);
    }

    /// <summary>Draws the low-resolution scene over the whole window and restores the default framebuffer.</summary>
    public void End(int windowWidth, int windowHeight)
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _gl.Viewport(0, 0, (uint)windowWidth, (uint)windowHeight);
        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
        _shader.Use();
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _color);
        _shader.SetUniform("uScene", 0);
        _shader.SetUniform("uSceneSize", new System.Numerics.Vector2(_size.Width, _size.Height));
        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        _gl.Enable(EnableCap.CullFace);
    }

    private unsafe void Recreate((int Width, int Height) size)
    {
        DeleteTargets();
        _size = size;
        _color = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _color);
        _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)size.Width, (uint)size.Height, 0,
            PixelFormat.Rgba, PixelType.UnsignedByte, null);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        _depth = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
        _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent32f, (uint)size.Width, (uint)size.Height);

        _framebuffer = _gl.GenFramebuffer();
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _color, 0);
        _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _depth);
        var status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Console.Error.WriteLine($"[Retro] Framebuffer incomplete: {status}");
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    private void DeleteTargets()
    {
        if (_framebuffer != 0) _gl.DeleteFramebuffer(_framebuffer);
        if (_color != 0) _gl.DeleteTexture(_color);
        if (_depth != 0) _gl.DeleteRenderbuffer(_depth);
        _framebuffer = _color = _depth = 0;
        _size = default;
    }

    public void Dispose()
    {
        DeleteTargets();
        _shader.Dispose();
        _gl.DeleteVertexArray(_vao);
    }
}
