using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// Draws the player as a body box, a head box and two small eye boxes facing the look direction in the size of the walking body, for the
/// third-person and debug cameras. Main thread only.
/// </summary>
public sealed class PlayerModel : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao;

    public static readonly Vector3 BodyColor = new(0.2f, 0.35f, 0.75f);
    public static readonly Vector3 HeadColor = new(0.93f, 0.76f, 0.6f);
    public static readonly Vector3 EyeColor = new(0.1f, 0.1f, 0.12f);
    /// <summary>Head height; the head is a cube this size on top of the body.</summary>
    public const float HeadSize = 0.5f;

    public PlayerModel(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "player.vert"), Path.Combine(dir, "player.frag"));
        _vao = gl.GenVertexArray();
    }

    /// <summary>
    /// Draws the model standing with its feet centred at <paramref name="feet"/>, its face towards the
    /// horizontal part of <paramref name="look"/>, scaled by the daylight.
    /// </summary>
    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 feet, Vector3 look, float daylight)
    {
        var facing = new Vector2(look.X, look.Z);
        facing = facing.LengthSquared() > 1e-6f ? Vector2.Normalize(facing) : -Vector2.UnitY;
        float half = PlayerBody.HalfWidth;
        float headBottom = PlayerBody.Height - HeadSize;
        float headHalf = HeadSize / 2;
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uFeet", feet);
        _shader.SetUniform("uFacing", facing);
        _gl.BindVertexArray(_vao);
        DrawBox(new Vector3(-half, 0, -half), new Vector3(half, headBottom, half), BodyColor * daylight);
        DrawBox(new Vector3(-headHalf, headBottom, -headHalf), new Vector3(headHalf, PlayerBody.Height, headHalf), HeadColor * daylight);
        // Two eyes just in front of the face, at eye height, so the facing direction shows.
        float eyeY = PlayerBody.EyeHeight;
        foreach (float x in new[] { -0.12f, 0.12f })
            DrawBox(new Vector3(x - 0.05f, eyeY - 0.05f, headHalf), new Vector3(x + 0.05f, eyeY + 0.05f, headHalf + 0.02f), EyeColor * daylight);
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
