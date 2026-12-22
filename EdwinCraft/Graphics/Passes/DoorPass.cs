using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Passes;

/// <summary>Draws the leaves of <see cref="DoorSwings"/>: a thin box for each half, with the block textures of the terrain.</summary>
/// <param name="block">The door block whose top and bottom textures the two halves show.</param>
public sealed class DoorPass(GL gl, DoorSwings doors, BlockRegistry registry, ushort block) : IRenderPass
{
    private readonly Shader _shader = new(gl, ShaderFile("door.vert"), ShaderFile("door.frag"));
    private readonly uint _vao = gl.GenVertexArray(); // The core profile needs one bound even without attributes.
    private readonly float _upper = registry.Get(block, BlockRegistry.Top), _lower = registry.Get(block, BlockRegistry.Bottom);

    private static string ShaderFile(string name) => Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", name);

    public int Order => PassOrder.Doors;

    public void Draw(in FrameContext frame)
    {
        if (doors.Doors.Count == 0) return;
        bool ready = false;
        foreach (var (door, swing) in doors.Doors)
        {
            var half = new Vector3(1.5f, door.Height * 0.5f, 1.5f); // Wherever the leaf points.
            var middle = new Vector3(door.X + 0.5f, door.Y + half.Y, door.Z + 0.5f);
            if (!frame.CullingFrustum.IntersectsBox(middle, half)) continue;
            if (!ready) Prepare(frame);
            ready = true;
            // The leaf's box starts at the hinge and reaches along +X.
            var hinge = door.Hinge;
            var turn = Matrix4x4.CreateRotationY(door.Angle(swing));
            for (int part = 0; part < door.Height; part++)
            {
                _shader.SetUniform("uModel", Matrix4x4.CreateScale(1, 1, Door.Thickness) * Matrix4x4.CreateTranslation(0.5f, part + 0.5f, 0)
                    * turn * Matrix4x4.CreateTranslation(frame.Origin.Relative(hinge)));
                _shader.SetUniform("uLayer", part == 0 ? _lower : _upper);
                gl.DrawArrays(PrimitiveType.Triangles, 0, 36);
            }
        }
        if (ready) gl.BindVertexArray(0);
    }

    private void Prepare(in FrameContext frame)
    {
        _shader.Use();
        _shader.SetUniform("uView", frame.View);
        _shader.SetUniform("uProjection", frame.Projection);
        _shader.SetUniform("uDepth", Door.Thickness);
        _shader.SetUniform("uTexture", 0);
        _shader.SetUniform("uDaylight", frame.Daylight);
        _shader.SetUniform("uCarriedLight", frame.CarriedLight);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uFogStart", frame.FogStart);
        _shader.SetUniform("uFogEnd", frame.FogEnd);
        frame.TerrainTexture.Bind(TextureUnit.Texture0);
        gl.BindVertexArray(_vao);
    }

    public void Dispose()
    {
        _shader.Dispose();
        gl.DeleteVertexArray(_vao);
    }
}
