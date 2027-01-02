using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Core.Terrain.Planet.Deep;

/// <summary>On which side of the closed rock over the deep world a viewer is. Far terrain of the other side is never seen, so it is not made.</summary>
public enum DeepSide : byte
{
    /// <summary>On the way through, where both sides may come into view.</summary>
    Both,
    Above,
    Below
}

public static class DeepSides
{
    // Halls and caves above end higher than the first height, and the hollow below begins under the second one.
    private const int AboveFrom = DeepMap.SeaBottom, BelowFrom = DeepMap.PlateBottom - 24;
    // So that nothing is made again and again for someone who stands on the border.
    private const int Slack = 8;

    /// <summary>The side for a viewer at a height, who was on <paramref name="before"/>.</summary>
    public static DeepSide Of(float y, DeepSide before) =>
        y > AboveFrom + (before == DeepSide.Above ? -Slack : 0) ? DeepSide.Above
        : y < BelowFrom + (before == DeepSide.Below ? Slack : 0) ? DeepSide.Below : DeepSide.Both;

    private static (int Low, int High) Heights(ChunkCoord node) => (node.Y * LodTree.Size(node.LodLevel), (node.Y + 1) * LodTree.Size(node.LodLevel));

    /// <summary>Whether a chunk lies wholly on the other side.</summary>
    public static bool Hides(this DeepSide side, ChunkCoord node) => side switch
    {
        DeepSide.Above => Heights(node).High <= DeepMap.PlateBottom,
        DeepSide.Below => Heights(node).Low >= DeepMap.PlateBottom,
        _ => false
    };

    /// <summary>Whether a far chunk looks different from another side.</summary>
    public static bool Changes(ChunkCoord node, DeepSide from, DeepSide to) =>
        from != to && (from.Hides(node) != to.Hides(node)
            // One that reaches through the rock shows the deep world only to those who may see it.
            || (from == DeepSide.Above) != (to == DeepSide.Above) && Heights(node).Low < DeepMap.Plate);
}
