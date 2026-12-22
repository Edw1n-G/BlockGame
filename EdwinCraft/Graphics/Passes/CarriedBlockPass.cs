using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Passes;

/// <summary>Draws the blocks characters have in their hands (<see cref="CharacterDraw.Held"/>): other players' and the own figure's.</summary>
/// <param name="characters">The characters of this frame, refilled by the owner.</param>
public sealed class CarriedBlockPass(GL gl, IReadOnlyList<CharacterDraw> characters, BlockRegistry blocks) : IRenderPass
{
    /// <summary>Edge of a carried block, in blocks.</summary>
    private const float Size = 0.2f;
    // Room a character with an outstretched arm takes, around its middle.
    private const float Reach = 1.6f;
    private static readonly int[] Faces = [BlockRegistry.Top, BlockRegistry.Bottom, BlockRegistry.Front, BlockRegistry.Back, BlockRegistry.Left, BlockRegistry.Right];

    private readonly Shader _shader = new(gl, ShaderFile("carried_block.vert"), ShaderFile("carried_block.frag"));
    private readonly uint _vao = gl.GenVertexArray(); // The core profile needs one bound even without attributes.
    private readonly Dictionary<CharacterModel, Vector3?> _palms = new(ReferenceEqualityComparer.Instance);
    private readonly float[] _layers = new float[6];

    private static string ShaderFile(string name) => Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", name);

    public int Order => PassOrder.CarriedBlocks;

    public void Draw(in FrameContext frame)
    {
        bool ready = false;
        foreach (var c in characters)
        {
            // The number came from another player's game, which may be wrong.
            if (c.Held == 0 || c.Held >= blocks.BlockCount) continue;
            if (!_palms.TryGetValue(c.Model, out var palm)) _palms[c.Model] = palm = FirstPersonArm.PalmOf(c.Model);
            if (palm is not { } hand) continue;
            if (!frame.CullingFrustum.IntersectsSphere(WorldWrap.NearestImage(c.Feet, frame.CullingPosition) + Vector3.UnitY, Reach)) continue;
            if (!ready) Prepare(frame);
            ready = true;
            DrawBlock(c.Held, InHand(c, hand, blocks, frame.ViewerPosition));
        }
        if (ready) gl.BindVertexArray(0);
    }

    /// <summary>Places the unit cube around the origin in a character's hand, relative to <paramref name="viewer"/>.</summary>
    internal static Matrix4x4 InHand(in CharacterDraw c, Vector3 palm, BlockRegistry blocks, Vector3 viewer)
    {
        var size = blocks.IsDoor(c.Held) ? new Vector3(0.7f, 1.4f, Door.Thickness) : Vector3.One;
        // A small block would be lost in the hand.
        if (blocks.ShapeOf(c.Held) == BlockShape.Small) size *= 1.7f;
        var feet = WorldWrap.NearestImage(c.Feet, viewer) - viewer;
        int forearm = c.Model.PartIndex(FirstPersonArm.LowerPart);
        return Matrix4x4.CreateScale(size * Size / c.Model.Scale)
            // Level while the forearm is held up.
            * Matrix4x4.CreateRotationX(CharacterAnimator.HoldAngle)
            // In the forearm's space the arm hangs down: the block sits before the palm.
            * Matrix4x4.CreateTranslation(palm + new Vector3(0, -0.35f, 0.45f) * Size / c.Model.Scale)
            * c.Pose[forearm] * CharacterRenderer.Placement(c, feet);
    }

    private void DrawBlock(ushort block, Matrix4x4 place)
    {
        for (int i = 0; i < _layers.Length; i++) _layers[i] = blocks.Get(block, Faces[i]);
        _shader.SetUniform("uModel", place);
        _shader.SetUniform("uLayers[0]", _layers);
        _shader.SetUniform("uGlow", blocks.GetLightEmission(block) > 0 ? 1f : 0f);
        foreach (byte box in BlockShapes.BoxCodes(blocks.ShapeOf(block)))
        {
            _shader.SetUniform("uBox", (int)box);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 36);
        }
    }

    private void Prepare(in FrameContext frame)
    {
        _shader.Use();
        // Positions are relative to the viewer already.
        var viewRotation = frame.View;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.SetUniform("uView", viewRotation);
        _shader.SetUniform("uProjection", frame.Projection);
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
