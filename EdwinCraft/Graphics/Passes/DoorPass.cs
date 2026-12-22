using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>Draws the leaves of <see cref="DoorSwings"/>: a thin box for each half, with the block textures of the terrain.</summary>
/// <param name="block">The door block whose top and bottom textures the two halves show.</param>
public sealed class DoorPass(Gpu gpu, DoorSwings doors, BlockRegistry registry, ushort block) : IRenderPass, IShadowCaster
{
    private RayShape? _cube;

    private readonly Shader _shader = new(gpu, Shader.PathOf("door.vert"), Shader.PathOf("door.frag"));
    private readonly float _upper = registry.Get(block, BlockRegistry.Top), _lower = registry.Get(block, BlockRegistry.Bottom);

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
            for (int part = 0; part < door.Height; part++)
            {
                _shader.SetUniform("uModel", Leaf(door, swing, part) * Matrix4x4.CreateTranslation(frame.Origin.Relative(door.Hinge)));
                _shader.SetUniform("uLayer", part == 0 ? _lower : _upper);
                gpu.Draw(_shader, DrawState.World, 36);
            }
        }
    }

    // Brings the unit cube around the origin into the place of one half of the leaf, seen from the hinge: the leaf's box
    // starts there and reaches along +X.
    private static Matrix4x4 Leaf(Door door, float swing, int part) =>
        Matrix4x4.CreateScale(1, 1, Door.Thickness) * Matrix4x4.CreateTranslation(0.5f, part + 0.5f, 0) * Matrix4x4.CreateRotationY(door.Angle(swing));

    public void CastShadows(SunShadows shadows)
    {
        foreach (var (door, swing) in doors.Doors)
        {
            if (!shadows.Reaches(door.Hinge, 2)) continue;
            _cube ??= BuildCube();
            for (int part = 0; part < door.Height; part++) shadows.Add(_cube, Leaf(door, swing, part), door.Hinge, ShadowKind.World);
        }
    }

    private RayShape BuildCube()
    {
        var corners = new Vector3[8];
        for (int i = 0; i < 8; i++) corners[i] = new Vector3(i & 1, i >> 1 & 1, i >> 2) - new Vector3(0.5f);
        ReadOnlySpan<uint> indices = [0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 3, 7, 1, 7, 5];
        return RayShape.Build(gpu, new RayTriangles(gpu.Upload<Vector3>(corners), 3 * sizeof(float), 8, gpu.Upload(indices), (uint)indices.Length));
    }

    private void Prepare(in FrameContext frame)
    {
        _shader.SetUniform("uView", frame.View);
        _shader.SetUniform("uProjection", frame.Projection);
        _shader.SetUniform("uDepth", Door.Thickness);
        frame.Light.SetOn(_shader);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uFogStart", frame.FogStart);
        _shader.SetUniform("uFogEnd", frame.FogEnd);
        _shader.SetTexture("uTexture", frame.TerrainTexture.Texture);
    }

    public void Dispose()
    {
        _cube?.Dispose();
        _shader.Dispose();
    }
}
