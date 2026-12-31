using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>Draws the blocks characters have in their hands (<see cref="CharacterDraw.Held"/>): other players' and the own figure's.</summary>
/// <param name="characters">The characters of this frame, refilled by the owner.</param>
public sealed class CarriedBlockPass(Gpu gpu, IReadOnlyList<CharacterDraw> characters, BlockRegistry blocks) : IRenderPass
{
    /// <summary>Edge of a carried block, in blocks.</summary>
    private const float Size = 0.2f;
    // Room a character with an outstretched arm takes, around its middle.
    private const float Reach = 1.6f;

    private readonly SingleBlocks _painter = new(gpu, blocks);
    private readonly Dictionary<CharacterModel, Vector3?> _palms = new(ReferenceEqualityComparer.Instance);

    public int Order => PassOrder.CarriedBlocks;

    public void Draw(in FrameContext frame)
    {
        bool ready = false;
        foreach (var c in characters)
        {
            // The number came from another player's game, which may be wrong.
            if (c.Hidden || c.Held == 0 || c.Held >= blocks.BlockCount) continue;
            if (!_palms.TryGetValue(c.Model, out var palm)) _palms[c.Model] = palm = FirstPersonArm.PalmOf(c.Model);
            if (palm is not { } hand) continue;
            if (!frame.CullingFrustum.IntersectsSphere(WorldWrap.NearestImage(c.Feet, frame.CullingPosition) + Vector3.UnitY, Reach)) continue;
            if (!ready) _painter.Begin(frame);
            ready = true;
            _painter.Draw(c.Held, InHand(c, hand, blocks, frame.ViewerPosition));
        }
    }

    /// <summary>Brings a block, as the unit cube around the origin, into the form it is carried in.</summary>
    internal static Matrix4x4 Shaped(BlockRegistry blocks, ushort block)
    {
        // The middle of a model lies in the middle of the hand, and small ones are shown larger.
        if (blocks.Models.Of(block)?.Model is { } model)
        {
            var extent = model.Max - model.Min;
            return Matrix4x4.CreateTranslation(new Vector3(0.5f) - (model.Min + model.Max) / 2)
                * Matrix4x4.CreateScale(1.4f / MathF.Max(extent.X, MathF.Max(extent.Y, extent.Z)));
        }
        // A door shows the picture of the whole leaf on its sides.
        var size = blocks.IsDoor(block) ? new Vector3(0.7f, 1.4f, Door.Thickness)
            // What cannot stand is only a picture.
            : blocks.CanStand(block) || blocks.IsBucket(block) ? Vector3.One : new Vector3(1, 1, 0.08f);
        var shape = blocks.ShapeOf(block);
        // A small block would be lost in the hand.
        if (shape == BlockShape.Small) size *= 1.7f;
        // What fills only the lower part of its cell lies in the middle of the hand, not low.
        float raise = shape == BlockShape.LowerHalf ? 0.25f : shape == BlockShape.Small ? 0.3f : 0;
        return Matrix4x4.CreateTranslation(0, raise, 0) * Matrix4x4.CreateScale(size);
    }

    /// <summary>Places the unit cube around the origin in a character's hand, relative to <paramref name="viewer"/>.</summary>
    internal static Matrix4x4 InHand(in CharacterDraw c, Vector3 palm, BlockRegistry blocks, Vector3 viewer)
    {
        var feet = WorldWrap.NearestImage(c.Feet, viewer) - viewer;
        int arm = FirstPersonArm.HandPartOf(c.Model);
        return Shaped(blocks, c.Held) * Matrix4x4.CreateScale(Size / c.Model.Scale)
            // Level while the arm is held up.
            * Matrix4x4.CreateRotationX(CharacterAnimator.HoldAngle)
            // In that space the arm hangs down: the block sits before the palm.
            * Matrix4x4.CreateTranslation(palm + new Vector3(0, -0.35f, 0.45f) * Size / c.Model.Scale)
            * c.Pose[arm] * CharacterRenderer.Placement(c, feet);
    }

    public void Dispose() => _painter.Dispose();
}
