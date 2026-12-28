using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>Draws the things that lie on the ground (<see cref="LooseItems"/>), small and slowly turning.</summary>
public sealed class LooseItemPass(Gpu gpu, LooseItems items, BlockRegistry blocks) : IRenderPass
{
    /// <summary>Edge of a block, and up to where things are drawn, in blocks.</summary>
    private const float Size = 0.28f, Distance = 48;
    private const float TurnsPerSecond = 0.2f, Float = 0.05f;

    private readonly SingleBlocks _painter = new(gpu, blocks);

    public int Order => PassOrder.CarriedBlocks;

    public void Draw(in FrameContext frame)
    {
        bool ready = false;
        foreach (var item in items.All)
        {
            var middle = WorldWrap.NearestImage(item.Position, frame.CullingPosition) + new Vector3(0, Size / 2 + Float * (1.5f + MathF.Sin(item.Age * 2)), 0);
            if (Vector3.DistanceSquared(middle, frame.CullingPosition) > Distance * Distance || !frame.CullingFrustum.IntersectsSphere(middle, Size * 1.5f)) continue;
            if (!ready) _painter.Begin(frame);
            ready = true;
            _painter.Draw(item.Item, CarriedBlockPass.Shaped(blocks, item.Item) * Matrix4x4.CreateScale(Size)
                * Matrix4x4.CreateRotationY(item.Age * TurnsPerSecond * MathF.Tau) * Matrix4x4.CreateTranslation(WorldWrap.NearestImage(middle, frame.ViewerPosition) - frame.ViewerPosition));
        }
    }

    public void Dispose() => _painter.Dispose();
}
