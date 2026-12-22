using EdwinCraft.Core.Terrain;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>The <see cref="LightWays"/> of other players' lanterns for carried_light.glsl: cubes behind each other in one 3D texture.</summary>
public sealed class LightWaysTexture : IDisposable
{
    /// <summary>All lights but the own one; must match carried_light.glsl.</summary>
    public const int Cubes = CarriedLights.Max - 1;
    /// <summary>Texture unit of <c>uLightWays</c>; nothing else uses it.</summary>
    private const uint Unit = 7;

    private readonly GL _gl;
    private readonly uint _texture;

    public LightWaysTexture(GL gl)
    {
        _gl = gl;
        gl.CreateTextures(TextureTarget.Texture3D, 1, out _texture);
        gl.TextureStorage3D(_texture, 1, SizedInternalFormat.RG8, LightWays.Size, LightWays.Size, LightWays.Size * Cubes);
        gl.TextureParameter(_texture, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        gl.TextureParameter(_texture, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TextureParameter(_texture, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        gl.TextureParameter(_texture, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        gl.TextureParameter(_texture, TextureParameterName.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
    }

    public unsafe void Upload(int cube, LightWays ways)
    {
        fixed (byte* cells = ways.Cells)
            _gl.TextureSubImage3D(_texture, 0, 0, 0, cube * LightWays.Size, LightWays.Size, LightWays.Size, LightWays.Size,
                PixelFormat.RG, PixelType.UnsignedByte, cells);
    }

    public void Bind() => _gl.BindTextureUnit(Unit, _texture);

    public void Dispose() => _gl.DeleteTexture(_texture);
}
