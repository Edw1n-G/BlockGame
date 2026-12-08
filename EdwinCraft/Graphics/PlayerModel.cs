using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// Draws the player as two boxes (body and head) in the size of the walking body, for the
/// third-person and debug cameras. Main thread only.
/// </summary>
public sealed class PlayerModel : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao;

    public static readonly Vector3 BodyColor = new(0.2f, 0.35f, 0.75f);
    public static readonly Vector3 HeadColor = new(0.93f, 0.76f, 0.6f);
    /// <summary>Head height; the head is a cube this size on top of the body.</summary>
    public const float HeadSize = 0.5f;

    public PlayerModel(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "player.vert"), Path.Combine(dir, "player.frag"));
        _vao = gl.GenVertexArray();
    }

    /// <summary>Draws the model standing with its feet centred at <paramref name="feet"/>, scaled by the daylight.</summary>
    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 feet, float daylight)
    {
        float half = PlayerBody.HalfWidth;
        float headBottom = feet.Y + PlayerBody.Height - HeadSize;
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _gl.BindVertexArray(_vao);
        DrawBox(new Vector3(feet.X - half, feet.Y, feet.Z - half), new Vector3(feet.X + half, headBottom, feet.Z + half), BodyColor * daylight);
        float headHalf = HeadSize / 2;
        DrawBox(new Vector3(feet.X - headHalf, headBottom, feet.Z - headHalf), new Vector3(feet.X + headHalf, headBottom + HeadSize, feet.Z + headHalf), HeadColor * daylight);
    }

    private void DrawBox(Vector3 min, Vector3 max, Vector3 color)
    {
        _shader.SetUniform("uMin", min);
        _shader.SetUniform("uMax", max);
        _shader.SetUniform("uColor", color);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 36);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteVertexArray(_vao);
    }
}
