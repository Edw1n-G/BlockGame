using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>
/// The player's arm and held block in first person, drawn over the world with a fixed field of view (zoom and sprint do
/// not stretch it). The arm is the player figure's own (<see cref="FirstPersonArm"/>). The owner sets
/// <see cref="Motion"/>'s state and <see cref="Visible"/> every frame.
/// </summary>
/// <param name="player">The player's model; null, or one without arm parts, shows the block alone.</param>
public sealed class HandPass(Gpu gpu, CharacterModel? player, HandMotion motion, BlockRegistry blocks) : IRenderPass
{
    /// <summary>Vertical field of view of the hand in degrees.</summary>
    public const float FieldOfView = 50;
    // View space in blocks: X right, Y up, -Z into the picture.
    private static readonly Vector3 Shoulder = new(0.36f, -0.42f, -0.12f), ElbowSide = new(0.5f, -1, 0);
    private static readonly Vector3 HandWithBlock = new(0.25f, -0.22f, -0.55f), EmptyHand = new(0.22f, -0.15f, -0.50f);
    private const float BlockSize = 0.09f;
    private static readonly int[] Faces = [BlockRegistry.Top, BlockRegistry.Bottom, BlockRegistry.Front, BlockRegistry.Back, BlockRegistry.Left, BlockRegistry.Right];

    private readonly CharacterRenderer _renderer = new(gpu);
    private readonly Shader _shader = new(gpu, Shader.PathOf("held.vert"), Shader.PathOf("held.frag"));
    private readonly FirstPersonArm? _arm = player != null ? FirstPersonArm.Of(player) : null;
    private readonly float[] _layers = new float[6];
    private readonly SceneLight _light = new() { Carried = CarriedLights.Create() };
    private readonly CharacterDraw[] _draw = new CharacterDraw[1];

    /// <summary>Whether the picture is taken from the player's eyes.</summary>
    public bool Visible { get; set; }
    /// <summary>Width of the picture divided by its height.</summary>
    public float AspectRatio { get; set; } = 16f / 9;

    /// <summary>Brightness of the lanterns of all players at the eyes.</summary>
    public float CarriedLight { get; set; }

    public int Order => PassOrder.Hand;

    public void Draw(in FrameContext frame)
    {
        if (!Visible || motion.Raised <= 0) return;
        var projection = DepthConvention.Reverse(Matrix4x4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(FieldOfView), AspectRatio, 0.02f, 4));
        var move = Movement(motion);
        // The nearest slice of the depth range: nothing in the world covers the hand, also when standing at a wall.
        var (width, height) = (gpu.Target.Width, gpu.Target.Height);
        gpu.SetArea(0, 0, width, height, farDepth: 0.95f);
        var hand = motion.Block != 0 ? HandWithBlock : EmptyHand;
        // The hand has its own space, so all lights together become one in the hand, as bright as they are at the eyes.
        _light.Carried[0] = new Vector4(hand, CarriedLight);
        _light.SetWorld(frame.Light);
        if (_arm != null)
        {
            _arm.Update(Shoulder, hand, ElbowSide, move);
            _draw[0] = new CharacterDraw(player!, Vector3.Zero, 0, _arm.Pose);
            _renderer.Draw(_draw, Vector3.Zero, Matrix4x4.Identity, projection, _light, frame.FogColor, 0, 0, held: true);
        }
        if (motion.Block != 0) DrawBlock(frame, projection, hand, move);
        gpu.SetArea(0, 0, width, height);
    }

    private void DrawBlock(in FrameContext frame, Matrix4x4 projection, Vector3 hand, Matrix4x4 move)
    {
        for (int i = 0; i < _layers.Length; i++) _layers[i] = blocks.Get(motion.Block, Faces[i]);
        var shape = blocks.ShapeOf(motion.Block);
        var place = CarriedBlockPass.Shaped(blocks, motion.Block) * Matrix4x4.CreateScale(BlockSize) * Matrix4x4.CreateRotationY(0.6f) * Matrix4x4.CreateRotationX(0.12f)
            * Matrix4x4.CreateTranslation(hand + new Vector3(-0.015f, 0.055f, -0.03f));
        _shader.SetUniform("uModel", place * move);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uView", frame.View);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uLayers", _layers);
        _shader.SetUniform("uGlow", blocks.GetLightEmission(motion.Block) > 0 ? 1f : 0f);
        _light.SetOn(_shader);
        _shader.SetTexture("uTexture", frame.TerrainTexture.Texture);
        foreach (byte box in BlockShapes.BoxCodes(shape))
        {
            _shader.SetUniform("uBox", (int)box);
            gpu.Draw(_shader, DrawState.World, 36);
        }
    }

    // Steps and turns shift the hand, a change of block lowers it, a swing turns it around the shoulder: up to the middle
    // of the picture and forward, then down and back.
    internal static Matrix4x4 Movement(HandMotion motion)
    {
        float swing = MathF.Sin(motion.Swing * MathF.PI), down = MathF.Sin(motion.Swing * motion.Swing * MathF.PI);
        return Matrix4x4.CreateTranslation(-Shoulder)
            * Matrix4x4.CreateRotationX(-0.22f * down + 0.3f * swing)
            * Matrix4x4.CreateRotationY(0.3f * swing)
            * Matrix4x4.CreateTranslation(Shoulder + new Vector3(motion.Offset, -0.12f * swing)
                + new Vector3(0, -0.45f * (1 - motion.Raised) * (1 - motion.Raised), 0));
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _shader.Dispose();
    }
}
