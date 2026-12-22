using System.Numerics;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// Depth pyramid (Hi-Z) of the frame being drawn, for occlusion culling in <c>cull.comp</c>. The target's depth is
/// first copied into a texture: the window has no texture to sample and may be multisampled, where the copy keeps one
/// sample per pixel. Graphics thread only.
/// </summary>
internal sealed unsafe class GlDepthPyramid(GL gl) : IDisposable
{
    internal const int TextureUnitIndex = 1;

    private readonly Shader _program = new(gl, Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", "hiz.comp"));
    private uint _copyFramebuffer, _copy, _pyramid;
    private (uint Framebuffer, int Width, int Height) _target;
    private int _levels, _size;
    /// <summary>The target's depth could not be copied; occlusion culling stays off.</summary>
    internal bool Failed { get; private set; }

    /// <summary>
    /// Builds the pyramid from the depth drawn so far into <paramref name="framebuffer"/> and binds it to
    /// <see cref="TextureUnitIndex"/>. False when this target's depth cannot be copied; draw without occlusion then.
    /// </summary>
    internal bool Build(uint framebuffer, int width, int height)
    {
        if (width <= 0 || height <= 0) return false;
        if (_target != (framebuffer, width, height)) Recreate(framebuffer, width, height);
        if (Failed) return false;

        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
        gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _copyFramebuffer);
        gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);

        _program.Use();
        gl.ActiveTexture(TextureUnit.Texture0 + TextureUnitIndex);
        gl.BindTexture(TextureTarget.Texture2D, _copy);
        int contentX = width, contentY = height;
        for (int level = 0; level < _levels; level++)
        {
            if (level == 1) gl.BindTexture(TextureTarget.Texture2D, _pyramid);
            _program.SetUniform("uSourceLevel", Math.Max(0, level - 1));
            _program.SetUniform("uSourceSize", contentX, contentY);
            gl.BindImageTexture(0, _pyramid, level, false, 0, BufferAccessARB.WriteOnly, InternalFormat.R32f);
            (contentX, contentY) = ((contentX + 1) / 2, (contentY + 1) / 2);
            gl.DispatchCompute((uint)(contentX + 7) / 8, (uint)(contentY + 7) / 8, 1);
            gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit);
        }
        gl.BindTexture(TextureTarget.Texture2D, _pyramid);
        gl.ActiveTexture(TextureUnit.Texture0);
        return true;
    }

    /// <summary>Binds the pyramid built last to <see cref="TextureUnitIndex"/>.</summary>
    internal void Bind() => gl.BindTextureUnit(TextureUnitIndex, _pyramid);

    private void Recreate(uint framebuffer, int width, int height)
    {
        DeleteTargets();
        _target = (framebuffer, width, height);
        // A depth copy needs the same format on both sides; the window's was chosen by the driver.
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        var depthAttachment = framebuffer == 0 ? GLEnum.Depth : GLEnum.DepthAttachment;
        var stencilAttachment = framebuffer == 0 ? GLEnum.Stencil : GLEnum.StencilAttachment;
        int depthBits = Parameter(depthAttachment, GLEnum.FramebufferAttachmentDepthSize);
        bool floating = Parameter(depthAttachment, GLEnum.FramebufferAttachmentComponentType) == (int)GLEnum.Float;
        gl.GetFramebufferAttachmentParameter(GLEnum.Framebuffer, stencilAttachment, GLEnum.FramebufferAttachmentObjectType, out int stencilType);
        bool stencil = stencilType != 0 && Parameter(stencilAttachment, GLEnum.FramebufferAttachmentStencilSize) > 0;
        var format = (floating, stencil, depthBits) switch
        {
            (true, true, _) => SizedInternalFormat.Depth32fStencil8,
            (true, false, _) => SizedInternalFormat.DepthComponent32f,
            (false, true, _) => SizedInternalFormat.Depth24Stencil8,
            (false, false, 16) => SizedInternalFormat.DepthComponent16,
            (false, false, 32) => SizedInternalFormat.DepthComponent32,
            _ => SizedInternalFormat.DepthComponent24
        };
        while (gl.GetError() != GLEnum.NoError) { }

        _copy = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, _copy);
        gl.TexStorage2D(TextureTarget.Texture2D, 1, format, (uint)width, (uint)height);
        NearestFiltering(TextureMinFilter.Nearest);
        _copyFramebuffer = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _copyFramebuffer);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, stencil ? FramebufferAttachment.DepthStencilAttachment : FramebufferAttachment.DepthAttachment,
            TextureTarget.Texture2D, _copy, 0);
        gl.DrawBuffer(DrawBufferMode.None);
        gl.ReadBuffer(ReadBufferMode.None);

        _size = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(width, height)) / 2;
        _size = Math.Max(1, _size);
        _levels = BitOperations.Log2((uint)_size) + 1;
        _pyramid = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, _pyramid);
        gl.TexStorage2D(TextureTarget.Texture2D, (uint)_levels, SizedInternalFormat.R32f, (uint)_size, (uint)_size);
        NearestFiltering(TextureMinFilter.NearestMipmapNearest);
        gl.BindTexture(TextureTarget.Texture2D, 0);

        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
        gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
        var error = gl.GetError();
        Failed = error != GLEnum.NoError;
        if (Failed) Console.Error.WriteLine($"[Hi-Z] Occlusion culling is off: the depth buffer cannot be copied ({error}, {format}).");
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);

        int Parameter(GLEnum attachment, GLEnum name)
        {
            gl.GetFramebufferAttachmentParameter(GLEnum.Framebuffer, attachment, name, out int value);
            return value;
        }

        void NearestFiltering(TextureMinFilter min)
        {
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)min);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        }
    }

    private void DeleteTargets()
    {
        if (_copyFramebuffer != 0) gl.DeleteFramebuffer(_copyFramebuffer);
        if (_copy != 0) gl.DeleteTexture(_copy);
        if (_pyramid != 0) gl.DeleteTexture(_pyramid);
        _copyFramebuffer = _copy = _pyramid = 0;
    }

    public void Dispose()
    {
        DeleteTargets();
        _program.Dispose();
    }
}
