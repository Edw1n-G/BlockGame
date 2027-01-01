using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Player;

/// <summary>Finds the tool a walking player works with among those in their equipment places (<see cref="Inventory.Works"/>), so nobody has to switch.</summary>
public static class Toolbox
{
    /// <summary>The fastest worn tool made for <paramref name="block"/> and strong enough for it; null means bare hands.</summary>
    public static Tool? For(ushort block, Inventory inventory, BlockRegistry registry)
    {
        Tool? best = null;
        foreach (var tool in registry.Tools)
            if (tool.Speed > (best?.Speed ?? 1) && inventory.Works(tool.Id) && registry.HasTag(block, tool.MineableTag) && tool.Strength >= registry.GetHardness(block)) best = tool;
        return best;
    }

    /// <summary>
    /// Whether a walking player breaks <paramref name="block"/> with <paramref name="tool"/>, which <see cref="For"/> found (null: bare hands).
    /// A block that no kind of tool is made for always breaks, so that nobody is shut in by one whose file forgot the tag.
    /// </summary>
    public static bool Breaks(Tool? tool, ushort block, BlockRegistry registry) =>
        tool != null || registry.GetHardness(block) <= Tool.HandStrength || !registry.Tools.Any(made => registry.HasTag(block, made.MineableTag));

    /// <summary>The weakest tool that breaks <paramref name="block"/>; null when bare hands do, or when no tool is strong enough.</summary>
    public static Tool? Needed(ushort block, BlockRegistry registry) => Breaks(null, block, registry) ? null
        : registry.Tools.Where(tool => registry.HasTag(block, tool.MineableTag) && tool.Strength >= registry.GetHardness(block)).MinBy(tool => tool.Strength);

    /// <summary>The worn tool of each kind, in the order of their kinds.</summary>
    public static IReadOnlyList<Tool> Best(Inventory inventory, BlockRegistry registry) =>
        [.. registry.Tools.Where(tool => inventory.Works(tool.Id))
            .GroupBy(tool => tool.Kind).OrderBy(kind => kind.Key, StringComparer.Ordinal).Select(kind => kind.MaxBy(tool => tool.Speed)!)];
}
